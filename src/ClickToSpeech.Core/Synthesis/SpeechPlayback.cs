using System.Runtime.InteropServices;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Synthesis;

// One block of one document: a paragraph or a heading, which both count as a paragraph for playing.
// Document indexes the list as passed to SpeechPlayback.Start and extended by AddDocument.
public readonly record struct PlaybackParagraph(int Document, int Block);

// The word being read: its paragraph, and the characters it covers in that block's text.
public readonly record struct PlaybackWord(PlaybackParagraph Paragraph, int Start, int Length);

// Read aloud: plays the documents in list order from a given paragraph, synthesising a few segments
// ahead of the player and never the whole document, so memory stays flat on a long PDF and a change of
// voice is heard soon. The first paragraph starts on its first sentence alone (SpeechPreview), which is
// what keeps first audio inside spec §5's 800 ms; every later segment is synthesised whole and joined
// as SegmentJoiner joins a saved file, at SpeechConverter's rate, so listening sounds like the file.
//
// The player pulls samples through PlaybackStream, and each segment is held in its own queue until
// the player reaches it. That is what lets a voice change drop the look-ahead: one queue for the whole
// run, as first planned, could not take back audio already put in it.
//
// A stream has one sample rate, as a MediaStreamSource has one format, and the engines differ (OneCore
// 16 kHz, SAPI5 22.05 kHz). So a voice change to the other engine ends the stream after the paragraph
// playing, and NextStreamAsync hands over a new one at the new rate. Not resampled: a resampled voice
// would no longer sound like its saved file, and the switch falls in the pause between paragraphs.
//
// Not reusable: Play after Stop starts a new one, as the engine keeps no resume point (Gavin 2026-10-29).
public sealed class SpeechPlayback
{
    // Segments synthesised and waiting behind the one playing: a few paragraphs, as the plan asked.
    // Counted in segments, not paragraphs, so a paragraph split for length can't hold more than this.
    public const int LookAhead = 3;

    private readonly object gate = new();
    private readonly List<IReadOnlyList<DocumentBlock>> documents;
    private readonly Func<Voice, IVoiceProvider> providerFor;
    private readonly CancellationToken cancellationToken;
    private readonly PlaybackParagraph start;
    private readonly List<QueuedSegment> ahead = [];
    private Voice voice;
    private VoiceSettings settings;
    private (PlaybackParagraph Paragraph, int Piece) next;
    private QueuedSegment? previous;
    private QueuedSegment? playing;
    private QueuedSegment? inFlight;
    private bool producerAtEnd;
    private bool producerStopped;
    private bool moreDocumentsExpected;
    private bool finished;
    private TaskCompletionSource changed = NewSignal();

    private SpeechPlayback(
        IEnumerable<IReadOnlyList<DocumentBlock>> documents,
        PlaybackParagraph start,
        Func<Voice, IVoiceProvider> providerFor,
        Voice voice,
        VoiceSettings settings,
        CancellationToken cancellationToken)
    {
        this.documents = documents.ToList();
        this.start = start;
        this.providerFor = providerFor;
        this.voice = voice;
        this.settings = settings;
        this.cancellationToken = cancellationToken;
        next = (start, 0);
    }

    // Completes when playback has ended; faults with VoiceFailedException as soon as a segment's
    // synthesis fails, while the audio already queued plays on to the stream's end; cancelled after a Stop.
    public Task Completion { get; private set; } = Task.CompletedTask;

    internal bool IsCancelled => cancellationToken.IsCancellationRequested;

    // Cancelling stops synthesis at once and ends the stream being read (Stop, Gavin 2026-10-29).
    public static SpeechPlayback Start(
        IEnumerable<IReadOnlyList<DocumentBlock>> documents,
        PlaybackParagraph from,
        Func<Voice, IVoiceProvider> providerFor,
        Voice voice,
        VoiceSettings settings,
        CancellationToken cancellationToken)
    {
        var playback = new SpeechPlayback(documents, from, providerFor, voice, settings, cancellationToken);
        if (from.Document < 0 || from.Document >= playback.documents.Count
            || from.Block < 0 || from.Block >= playback.documents[from.Document].Count)
        {
            throw new ArgumentOutOfRangeException(nameof(from), from, "There is no such paragraph to start at.");
        }

        playback.Completion = Task.Run(playback.ProduceAsync, CancellationToken.None);
        return playback;
    }

    // The first stream once its first sentence is ready, and after a stream has ended (its ReadAsync
    // returned 0), the one that carries on at another sample rate. Null when nothing is left to play.
    public async Task<PlaybackStream?> NextStreamAsync(CancellationToken cancellationToken)
    {
        QueuedSegment? first = await TakeNextAsync(sampleRate: null, cancellationToken);
        return first is null ? null : new PlaybackStream(this, first);
    }

    // Documents added while playing join the end of what will be played (Gavin 2026-10-29). Too late
    // once playback has ended: the caller is no longer playing by then.
    public void AddDocument(IReadOnlyList<DocumentBlock> blocks)
    {
        lock (gate)
        {
            if (finished)
            {
                return;
            }

            documents.Add(blocks);
            producerAtEnd = false;
            Signal();
        }
    }

    // Set while a document that will follow the last one added is still being read: the stream then
    // waits at the end of what it has instead of ending, until AddDocument gives it more or this is
    // cleared. Without it, a short document ahead of a slow OCR scan would end playback there.
    public bool MoreDocumentsExpected
    {
        get
        {
            lock (gate)
            {
                return moreDocumentsExpected;
            }
        }

        set
        {
            lock (gate)
            {
                moreDocumentsExpected = value;
                Signal();
            }
        }
    }

    // A change while playing takes effect from the next paragraph (Gavin 2026-10-29): what is already
    // synthesised for later paragraphs is dropped and made again. The rest of the paragraph playing,
    // a split paragraph's later pieces included, keeps the voice it started with.
    public void ChangeVoice(Voice newVoice, VoiceSettings newSettings)
    {
        CancellationTokenSource? cancelInFlight = null;
        lock (gate)
        {
            voice = newVoice;
            settings = newSettings;
            PlaybackParagraph current = playing?.Paragraph ?? start;
            int firstLater = ahead.FindIndex(item => item.Paragraph != current);
            bool inFlightIsLater = inFlight is not null && inFlight.Paragraph != current;
            if (firstLater < 0 && !inFlightIsLater)
            {
                return;
            }

            if (firstLater >= 0)
            {
                ahead.RemoveRange(firstLater, ahead.Count - firstLater);
            }

            if (inFlightIsLater)
            {
                inFlight!.IsDropped = true;
                cancelInFlight = inFlight.Cancellation;
            }

            previous = ahead.Count > 0 ? ahead[^1] : playing;
            next = (current with { Block = current.Block + 1 }, 0);
            producerAtEnd = false;
            Signal();
        }

        // Outside the lock: a cancel can run the producer's continuation inline, which takes the lock.
        try
        {
            cancelInFlight?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The synthesis ended meanwhile and the producer disposed its source: nothing to cancel.
        }
    }

    // The next segment for a stream at sampleRate (any rate when null), or null when that stream
    // ends: playback is over, stopped, or the next segment is at another rate.
    internal async Task<QueuedSegment?> TakeNextAsync(int? sampleRate, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task wait;
            lock (gate)
            {
                if (IsCancelled)
                {
                    return null;
                }

                if (ahead.Count > 0)
                {
                    QueuedSegment item = ahead[0];
                    if (sampleRate is int rate && item.SampleRate != rate)
                    {
                        return null;
                    }

                    ahead.RemoveAt(0);
                    playing = item;
                    Signal();
                    return item;
                }

                if ((producerAtEnd && !moreDocumentsExpected) || producerStopped)
                {
                    finished = true;
                    Signal();
                    return null;
                }

                wait = changed.Task;
            }

            await wait.WaitAsync(cancellationToken);
        }
    }

    private async Task ProduceAsync()
    {
        using CancellationTokenRegistration wakeOnStop = cancellationToken.Register(() =>
        {
            lock (gate)
            {
                Signal();
            }
        });
        try
        {
            while (true)
            {
                // A call that ignored the cancel (SAPI5 can't be interrupted) must not be followed by another.
                cancellationToken.ThrowIfCancellationRequested();
                QueuedSegment? item = null;
                Task wait;
                lock (gate)
                {
                    if (finished)
                    {
                        return;
                    }

                    if (ahead.Count < LookAhead)
                    {
                        item = PickNext();
                        if (item is null && !producerAtEnd)
                        {
                            // A reader that has played everything queued can now end, unless a document
                            // is added first.
                            producerAtEnd = true;
                            Signal();
                        }
                    }

                    wait = changed.Task;
                }

                if (item is null)
                {
                    await wait.WaitAsync(cancellationToken);
                    continue;
                }

                try
                {
                    await SynthesizeAsync(item);
                }
                catch (Exception) when (item.IsDropped && !IsCancelled)
                {
                    // Dropped by a voice change mid-synthesis, so its audio was never going to play. A call
                    // that ignored the cancel (SAPI5 can't be interrupted) may fail rather than cancel, and
                    // that is ignored too rather than ending playback (Gavin 2026-10-31). The loop carries
                    // on from the next paragraph.
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Whatever a third-party voice throws, wrapped so the caller can name it.
                    throw new VoiceFailedException(item.Voice, ex);
                }
                finally
                {
                    item.Cancellation.Dispose();
                }
            }
        }
        finally
        {
            lock (gate)
            {
                inFlight = null;
                producerStopped = true;
                Signal();
            }
        }
    }

    // Under the lock: the segment at the cursor, as the one now being synthesised, or null past the
    // last document. The cursor moves on over the ends of blocks and documents.
    private QueuedSegment? PickNext()
    {
        while (true)
        {
            (PlaybackParagraph paragraph, int piece) = next;
            if (paragraph.Document >= documents.Count)
            {
                return null;
            }

            IReadOnlyList<DocumentBlock> blocks = documents[paragraph.Document];
            if (paragraph.Block >= blocks.Count)
            {
                next = (new PlaybackParagraph(paragraph.Document + 1, 0), 0);
                continue;
            }

            IReadOnlyList<SpeechSegment> segments = Segmenter.Split([blocks[paragraph.Block]]);
            if (piece >= segments.Count)
            {
                next = (paragraph with { Block = paragraph.Block + 1 }, 0);
                continue;
            }

            // A later piece of a split paragraph keeps that paragraph's voice. Segmenter joins a piece's
            // sentences with one space, the only whitespace DocumentBlock's text has, so the pieces before
            // it and the space after each say where it starts in the paragraph.
            QueuedSegment? sameParagraph = piece > 0 ? previous : null;
            inFlight = new QueuedSegment(
                paragraph,
                piece,
                segments.Take(piece).Sum(before => before.Text.Length + 1),
                segments[piece],
                sameParagraph?.Voice ?? voice,
                sameParagraph?.Settings ?? settings,
                previous?.End,
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken));
            return inFlight;
        }
    }

    private async Task SynthesizeAsync(QueuedSegment item)
    {
        if (item.JoinsTo is null)
        {
            await SynthesizeFirstAsync(item);
            return;
        }

        SpokenClip spoken = await providerFor(item.Voice).SynthesizeSsmlAsync(
            item.Voice,
            Ssml.ForText(item.Segment.Text, item.Voice.Language, item.Settings.Pitch),
            SpeechConverter.RateFor(item.Segment, item.Settings),
            item.Cancellation.Token);
        MonoPcm clip = spoken.Audio;
        short[] audio = JoinPauses.WithoutTrailingZeros(clip.Samples).ToArray();
        int silence = item.JoinsTo.SilenceBefore(item.Segment, clip.Samples, clip.SampleRate);
        item.SampleRate = clip.SampleRate;
        item.Words.Value = Ssml.WordsInText(spoken.Words, item.Segment.Text)
            .Select(word => word.Shifted(silence, item.TextStart))
            .ToList();
        item.Samples.Append(new short[silence]);
        item.Samples.Append(audio);
        item.Samples.Complete();
        item.End = SegmentEnd.Of(item.Segment, audio, clip.SampleRate);
        lock (gate)
        {
            Finish(item, queue: true);
        }
    }

    // The paragraph played first goes out as soon as its first sentence is ready, and the rest of it
    // follows into the same queue. It is the paragraph playing, so a voice change never drops it.
    private async Task SynthesizeFirstAsync(QueuedSegment item)
    {
        try
        {
            SpeechPreview preview = await SpeechPreview.StartAsync(
                providerFor(item.Voice), item.Voice, item.Segment, item.Settings, item.Cancellation.Token);
            item.SampleRate = preview.SampleRate;
            lock (gate)
            {
                ahead.Add(item);
                Signal();
            }

            // Every sample is kept as well as passed on, for the join after this paragraph. The preview
            // has a sample's words before the sample, so taking them first keeps the player's lookups
            // complete. Playback starts at a paragraph's first piece, so their characters need no shift.
            var audio = new List<short>();
            var buffer = new short[preview.SampleRate];
            int count;
            item.Words.Value = preview.Words;
            while ((count = await preview.Samples.ReadAsync(buffer, item.Cancellation.Token)) > 0)
            {
                item.Words.Value = preview.Words;
                short[] piece = buffer[..count];
                audio.AddRange(piece);
                item.Samples.Append(piece);
            }

            await preview.Rest;
            item.End = SegmentEnd.Of(item.Segment, CollectionsMarshal.AsSpan(audio), preview.SampleRate);
        }
        finally
        {
            item.Samples.Complete();
        }

        lock (gate)
        {
            Finish(item, queue: false);
        }
    }

    // Under the lock: item is synthesised. Unless a voice change dropped it meanwhile, the cursor
    // moves past it and the next segment joins to it.
    private void Finish(QueuedSegment item, bool queue)
    {
        inFlight = null;
        if (!item.IsDropped)
        {
            if (queue)
            {
                ahead.Add(item);
            }

            previous = item;
            next = (item.Paragraph, item.Piece + 1);
        }

        Signal();
    }

    // Under the lock. Every wait re-checks the state after it, so one signal can wake them all.
    private void Signal()
    {
        TaskCompletionSource signalled = changed;
        changed = NewSignal();
        signalled.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

// One synthesiser call's audio on its way to the player, with the join before it already at its start.
internal sealed class QueuedSegment(
    PlaybackParagraph paragraph,
    int piece,
    int textStart,
    SpeechSegment segment,
    Voice voice,
    VoiceSettings settings,
    SegmentEnd? joinsTo,
    CancellationTokenSource cancellation)
{
    public PlaybackParagraph Paragraph { get; } = paragraph;

    // Which piece of a paragraph split for length (Segmenter); 0 for most.
    public int Piece { get; } = piece;

    // Where Segment's text starts in the paragraph's.
    public int TextStart { get; } = textStart;

    public SpeechSegment Segment { get; } = segment;

    public Voice Voice { get; } = voice;

    public VoiceSettings Settings { get; } = settings;

    // The end of the segment before, or null for the first segment played.
    public SegmentEnd? JoinsTo { get; } = joinsTo;

    public CancellationTokenSource Cancellation { get; } = cancellation;

    public PcmQueue Samples { get; } = new();

    // Set before the segment is queued for the player.
    public int SampleRate { get; set; }

    // Set before Samples completes.
    public SegmentEnd? End { get; set; }

    public SegmentWords Words { get; } = new();

    // Set under SpeechPlayback's lock.
    public bool IsDropped { get; set; }
}

// One segment's words, positioned in its samples and in the paragraph's text. Apart from the segment
// so a stream can keep them for lookups without keeping every clip it has played. Set by synthesis
// before the samples they time are queued, and read by the player's thread.
internal sealed class SegmentWords
{
    private IReadOnlyList<WordTiming> words = [];

    public IReadOnlyList<WordTiming> Value
    {
        get => Volatile.Read(ref words);
        set => Volatile.Write(ref words, value);
    }
}

// The samples for one player, at one sample rate, and which paragraph and word are at each of them.
public sealed class PlaybackStream
{
    private readonly SpeechPlayback playback;
    private readonly List<(long Start, PlaybackParagraph Paragraph, SegmentWords Words)> segmentStarts = [];
    private QueuedSegment current;
    private long position;

    internal PlaybackStream(SpeechPlayback playback, QueuedSegment first)
    {
        this.playback = playback;
        current = first;
        SampleRate = first.SampleRate;
        segmentStarts.Add((0, first.Paragraph, first.Words));
    }

    public int SampleRate { get; }

    // Copies up to buffer.Length samples into buffer, waiting for synthesis if the player has caught
    // up with it. 0 means this stream has ended; NextStreamAsync then says whether another follows.
    public async Task<int> ReadAsync(short[] buffer, CancellationToken cancellationToken)
    {
        while (!playback.IsCancelled)
        {
            int count = await current.Samples.ReadAsync(buffer, cancellationToken);
            if (count > 0)
            {
                position += count;
                return count;
            }

            QueuedSegment? next = await playback.TakeNextAsync(SampleRate, cancellationToken);
            if (next is null)
            {
                return 0;
            }

            current = next;
            lock (segmentStarts)
            {
                segmentStarts.Add((position, next.Paragraph, next.Words));
            }
        }

        return 0;
    }

    // The paragraph being read at samplePosition, counted from this stream's start. The pause before
    // a paragraph counts as part of it, so the highlight moves on as the previous paragraph's quiet ends.
    public PlaybackParagraph ParagraphAt(long samplePosition)
    {
        lock (segmentStarts)
        {
            return segmentStarts[SegmentIndexAt(samplePosition)].Paragraph;
        }
    }

    // The word being read at samplePosition: the last to start by then in ParagraphAt's paragraph, so
    // it stays lit through the pause after it and across the join inside a split paragraph. Null in
    // the pause before a paragraph's first word, and throughout for a voice that reports no words.
    public PlaybackWord? WordAt(long samplePosition)
    {
        lock (segmentStarts)
        {
            int index = SegmentIndexAt(samplePosition);
            PlaybackParagraph paragraph = segmentStarts[index].Paragraph;
            for (; index >= 0 && segmentStarts[index].Paragraph == paragraph; index--)
            {
                (long start, _, SegmentWords segmentWords) = segmentStarts[index];
                IReadOnlyList<WordTiming> words = segmentWords.Value;
                for (int word = words.Count - 1; word >= 0; word--)
                {
                    if (start + words[word].Sample <= samplePosition)
                    {
                        return new PlaybackWord(paragraph, words[word].TextStart, words[word].TextLength);
                    }
                }
            }

            return null;
        }
    }

    // Under the lock.
    private int SegmentIndexAt(long samplePosition) =>
        Math.Max(segmentStarts.FindLastIndex(start => start.Start <= samplePosition), 0);
}
