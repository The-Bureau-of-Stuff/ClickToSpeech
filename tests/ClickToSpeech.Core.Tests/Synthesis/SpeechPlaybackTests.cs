using System.Diagnostics;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Tests.Synthesis;

// Every fake clip is one constant level, unique to its call, so any sample heard can be traced back
// to the synthesiser call (and so the paragraph, voice and rate) that made it.
public sealed class SpeechPlaybackTests
{
    private static readonly Voice OneCoreVoice = new(VoiceEngine.OneCore, "zira", "Zira", "en-US");
    private static readonly Voice SapiVoice = new(VoiceEngine.Sapi5, "bdl", "Bdl", "en-US");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // Long enough that Segmenter splits it in two.
    private static readonly string LongParagraph = string.Join(
        " ", Enumerable.Range(1, 40).Select(number => $"Sentence number {number} pads the paragraph out."));

    // Spec §5. The fake takes 3 ms per SSML character, so the whole first paragraph would take over a
    // second; the first sentence alone fits, which is what starting on it is for.
    [Fact]
    public async Task FirstAudio_ArrivesWithinSpecsLimitAsItWaitsOnlyForTheFirstSentence()
    {
        const string first = "A short first sentence. Then a much longer second sentence follows it, with more words "
            + "in it than the first, and a third one after that goes on for a while longer still. And a fourth. "
            + "It keeps going, so the paragraph as a whole takes far longer to make than its first sentence does.";
        var provider = new FakeProvider
        {
            BeforeReturning = (_, ssml, token) => Task.Delay(ssml.Length * 3, token),
        };
        var limit = TimeSpan.FromMilliseconds(800);
        Assert.True(Ssml.ForText(first, "en-US", VoicePitch.Medium).Length * 3 > limit.TotalMilliseconds);

        var clock = Stopwatch.StartNew();
        SpeechPlayback playback = Start(provider, [Doc(first, "Another paragraph.", "And one more.")]);
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        short[] buffer = new short[100];
        int count = await stream.ReadAsync(buffer, CancellationToken.None).WaitAsync(Timeout);
        clock.Stop();

        Assert.Equal(100, count);
        Assert.Equal(FakeProvider.LevelOf(0), buffer[0]);
        Assert.Contains("<s>A short first sentence.</s>", provider.Calls[0].Ssml);
        Assert.DoesNotContain("second", provider.Calls[0].Ssml);
        Assert.True(clock.Elapsed < limit, $"First audio took {clock.Elapsed.TotalMilliseconds} ms.");
    }

    [Fact]
    public async Task LookAhead_NeverRunsMoreThanItsBoundAheadOfThePlayer()
    {
        var provider = new FakeProvider();
        SpeechPlayback playback = Start(provider, [Doc(Enumerable.Range(1, 10).Select(n => $"Paragraph {n}."))]);
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;

        // The paragraph playing plus LookAhead behind it, and no more while the player stays put.
        await WaitUntil(() => provider.Calls.Count == 1 + SpeechPlayback.LookAhead);
        await Task.Delay(300);
        Assert.Equal(1 + SpeechPlayback.LookAhead, provider.Calls.Count);

        // Reading into the second paragraph frees one place.
        short[] buffer = new short[FakeProvider.ClipLength];
        Assert.Equal(FakeProvider.ClipLength, await stream.ReadAsync(buffer, CancellationToken.None));
        await stream.ReadAsync(buffer, CancellationToken.None);
        await WaitUntil(() => provider.Calls.Count == 2 + SpeechPlayback.LookAhead);
        await Task.Delay(300);
        Assert.Equal(2 + SpeechPlayback.LookAhead, provider.Calls.Count);
    }

    // The fake ignores the token while blocked, as a SAPI5 call does, so the test shows the engine
    // makes no further call once the one in progress returns.
    [Fact]
    public async Task Cancel_MakesNoFurtherSynthesisCallsAndEndsTheStream()
    {
        var release = new TaskCompletionSource();
        var provider = new FakeProvider { BeforeReturning = (index, _, _) => index == 0 ? Task.CompletedTask : release.Task };
        using var cancellation = new CancellationTokenSource();
        SpeechPlayback playback =
            Start(provider, [Doc("One.", "Two.", "Three.", "Four.")], cancellationToken: cancellation.Token);
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        await WaitUntil(() => provider.Calls.Count == 2);

        cancellation.Cancel();
        release.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => playback.Completion.WaitAsync(Timeout));
        Assert.Equal(0, await stream.ReadAsync(new short[100], CancellationToken.None).WaitAsync(Timeout));
        await Task.Delay(300);
        Assert.Equal(2, provider.Calls.Count);
    }

    // Calls: 0 the heading, 1 and 2 the two pieces of the long paragraph, 3 the second document.
    [Fact]
    public async Task ParagraphAt_MapsEverySampleToItsParagraphAcrossASplitParagraphAndDocuments()
    {
        Assert.Equal(2, Segmenter.Split([new DocumentBlock(BlockKind.Paragraph, LongParagraph)]).Count);
        var provider = new FakeProvider();
        IReadOnlyList<DocumentBlock> first =
            [new DocumentBlock(BlockKind.Heading, "Intro"), new DocumentBlock(BlockKind.Paragraph, LongParagraph)];
        SpeechPlayback playback = Start(provider, [first, Doc("The last one.")]);

        (PlaybackStream stream, short[] samples) = await ReadOnlyStreamAsync(playback);

        Assert.Equal(4, provider.Calls.Count);
        PlaybackParagraph[] paragraphOfCall = [new(0, 0), new(0, 1), new(0, 1), new(1, 0)];
        for (int position = 0; position < samples.Length; position++)
        {
            if (samples[position] != 0)
            {
                Assert.Equal(paragraphOfCall[FakeProvider.CallOf(samples[position])], stream.ParagraphAt(position));
            }
        }
    }

    // Calls: 0 and 1 the long paragraph's first piece (its first sentence, then the rest), 2 its second
    // piece, 3 the next paragraph. Each clip's first word starts WordSample in, so it must be found
    // exactly that far past the clip's first sample whatever silence the join put before it, and the
    // second piece's words must point into the whole paragraph, not into the piece.
    [Fact]
    public async Task WordAt_FollowsEachClipThroughItsJoinAndIntoTheWholeParagraph()
    {
        IReadOnlyList<SpeechSegment> pieces = Segmenter.Split([new DocumentBlock(BlockKind.Paragraph, LongParagraph)]);
        Assert.Equal(2, pieces.Count);
        const string next = "Sentence number 99 ends it.";
        var provider = new FakeProvider { ReportsWords = true };
        SpeechPlayback playback = Start(provider, [Doc(LongParagraph, next)]);

        (PlaybackStream stream, short[] samples) = await ReadOnlyStreamAsync(playback);

        Assert.Equal(4, provider.Calls.Count);
        int restStart = LongParagraph.IndexOf("Sentence number 2 ", StringComparison.Ordinal);
        int secondPieceStart = LongParagraph.IndexOf(pieces[1].Text, StringComparison.Ordinal);
        Assert.True(secondPieceStart > 0);
        var paragraph = new PlaybackParagraph(0, 0);
        int secondPiece = Array.IndexOf(samples, FakeProvider.LevelOf(2));
        Assert.Equal(
            new PlaybackWord(paragraph, restStart + 9, 6), stream.WordAt(secondPiece + FakeProvider.WordSample - 1));
        Assert.Equal(
            new PlaybackWord(paragraph, secondPieceStart, 8), stream.WordAt(secondPiece + FakeProvider.WordSample));
        Assert.Equal(
            new PlaybackWord(paragraph, secondPieceStart + 9, 6),
            stream.WordAt(secondPiece + FakeProvider.SecondWordSample));

        // In the pause before the next paragraph and up to its first word, nothing is lit in it.
        int nextClip = Array.IndexOf(samples, FakeProvider.LevelOf(3));
        Assert.Equal(new PlaybackParagraph(0, 1), stream.ParagraphAt(nextClip - 1));
        Assert.Null(stream.WordAt(nextClip - 1));
        Assert.Null(stream.WordAt(nextClip + FakeProvider.WordSample - 1));
        Assert.Equal(new PlaybackWord(new(0, 1), 0, 8), stream.WordAt(nextClip + FakeProvider.WordSample));
    }

    [Fact]
    public async Task WordAt_AVoiceThatReportsNoWords_GivesNoneAndTheParagraphStill()
    {
        var provider = new FakeProvider();
        SpeechPlayback playback = Start(provider, [Doc("One.", "Two.")]);

        (PlaybackStream stream, short[] samples) = await ReadOnlyStreamAsync(playback);

        Assert.All(Enumerable.Range(0, samples.Length), position => Assert.Null(stream.WordAt(position)));
        Assert.Equal(new PlaybackParagraph(0, 1), stream.ParagraphAt(samples.Length - 1));
    }

    // Listening must sound like the saved file: JoinPauses' pauses and the heading rate.
    [Fact]
    public async Task Joins_AreTheSavedFilesPausesAndHeadingsReadSlower()
    {
        var provider = new FakeProvider();
        IReadOnlyList<DocumentBlock> document =
        [
            new DocumentBlock(BlockKind.Heading, "Title"),
            new DocumentBlock(BlockKind.Paragraph, "One."),
            new DocumentBlock(BlockKind.Paragraph, "Two."),
        ];
        SpeechPlayback playback = Start(provider, [document], settings: new VoiceSettings(1.5));

        (_, short[] samples) = await ReadOnlyStreamAsync(playback);

        short[] expected =
        [
            .. Clip(0), .. new short[(int)Math.Round(1.1 * 16000)],
            .. Clip(1), .. new short[(int)Math.Round(1.3 * 16000)],
            .. Clip(2),
        ];
        Assert.Equal(expected, samples);
        Assert.Equal([1.5 * SpeechConverter.HeadingRate, 1.5, 1.5], provider.Calls.Select(call => call.Rate));
    }

    [Fact]
    public async Task Start_FromAGivenParagraph_PlaysFromThereOn()
    {
        var provider = new FakeProvider();
        SpeechPlayback playback = Start(provider, [Doc("One.", "Two."), Doc("Three.", "Four.")], from: new(1, 0));

        (PlaybackStream stream, _) = await ReadOnlyStreamAsync(playback);

        Assert.Equal(2, provider.Calls.Count);
        Assert.Contains("Three.", provider.Calls[0].Ssml);
        Assert.Equal(new PlaybackParagraph(1, 0), stream.ParagraphAt(0));
    }

    // Changed while the first paragraph plays: the three behind it, already made at the old rate,
    // are dropped and made again, so every paragraph after the first is heard at the new one.
    [Fact]
    public async Task ChangeVoice_AppliesFromTheNextParagraphAndDropsTheLookAhead()
    {
        var provider = new FakeProvider();
        SpeechPlayback playback = Start(provider, [Doc("One.", "Two.", "Three.", "Four.", "Five.")]);
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        await WaitUntil(() => provider.Calls.Count == 1 + SpeechPlayback.LookAhead);

        playback.ChangeVoice(OneCoreVoice, new VoiceSettings(1.5));
        short[] samples = await ReadAllAsync(stream);

        IReadOnlyList<FakeProvider.Call> calls = provider.Calls;
        Assert.Equal(8, calls.Count);
        Assert.Equal(4, calls.Count(call => call.Rate == 1.5));
        for (int position = 0; position < samples.Length; position++)
        {
            if (samples[position] != 0)
            {
                double expectedRate = stream.ParagraphAt(position).Block == 0 ? 1.0 : 1.5;
                Assert.Equal(expectedRate, calls[FakeProvider.CallOf(samples[position])].Rate);
            }
        }

        Assert.Equal(new PlaybackParagraph(0, 4), stream.ParagraphAt(samples.Length - 1));
    }

    // The voice changes while the first piece of a split paragraph is still being made, so the second
    // piece is synthesised after the change: it keeps the paragraph's rate, and only the next paragraph
    // takes the new one.
    [Fact]
    public async Task ChangeVoice_TheRestOfASplitParagraphPlayingKeepsItsVoice()
    {
        var release = new TaskCompletionSource();
        var provider = new FakeProvider { BeforeReturning = (index, _, _) => index == 1 ? release.Task : Task.CompletedTask };
        SpeechPlayback playback = Start(provider, [Doc(LongParagraph, "After it.")]);
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        await WaitUntil(() => provider.Calls.Count == 2);

        playback.ChangeVoice(OneCoreVoice, new VoiceSettings(1.5));
        release.SetResult();
        await ReadAllAsync(stream);

        Assert.Equal([1.0, 1.0, 1.0, 1.5], provider.Calls.Select(call => call.Rate));
        Assert.Contains("After it.", provider.Calls[3].Ssml);
    }

    // OneCore makes 16 kHz and SAPI5 22.05 kHz; a stream has one rate. The first stream ends after the
    // paragraph playing and a second carries on at the new rate, starting with the paragraph pause.
    [Fact]
    public async Task ChangeVoice_ToTheOtherEngine_CarriesOnInANewStreamAtItsRate()
    {
        var provider = new FakeProvider();
        SpeechPlayback playback = Start(provider, [Doc("One.", "Two.", "Three.")]);
        PlaybackStream first = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        await WaitUntil(() => provider.Calls.Count == 3);

        playback.ChangeVoice(SapiVoice, new VoiceSettings());
        short[] firstSamples = await ReadAllAsync(first);
        PlaybackStream second = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        short[] secondSamples = await ReadAllAsync(second);

        Assert.Equal(Clip(0), firstSamples);
        Assert.Equal(22050, second.SampleRate);
        int pause = (int)Math.Round(1.3 * 22050);
        short[] expected = [.. new short[pause], .. Clip(3), .. new short[pause], .. Clip(4)];
        Assert.Equal(expected, secondSamples);
        Assert.Equal(new PlaybackParagraph(0, 1), second.ParagraphAt(0));
        Assert.Null(await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout));
        await playback.Completion.WaitAsync(Timeout);
    }

    // Added once synthesis had reached the end of the list, so the engine must pick up again.
    [Fact]
    public async Task AddDocument_WhilePlaying_IsPlayedAfterTheOthers()
    {
        var provider = new FakeProvider();
        SpeechPlayback playback = Start(provider, [Doc("One.", "Two.")]);
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        await WaitUntil(() => provider.Calls.Count == 2);
        await Task.Delay(100);

        playback.AddDocument(Doc("Added later."));
        short[] samples = await ReadAllAsync(stream);

        Assert.Equal(3, provider.Calls.Count);
        Assert.Contains("Added later.", provider.Calls[2].Ssml);
        Assert.Equal(FakeProvider.LevelOf(2), samples[^1]);
        Assert.Equal(new PlaybackParagraph(1, 0), stream.ParagraphAt(samples.Length - 1));
    }

    // A broken voice mid-document: what was already made still plays, then playback ends with the error.
    [Fact]
    public async Task SynthesisFails_PlaysWhatWasQueuedThenCompletionFaults()
    {
        var provider = new FakeProvider
        {
            BeforeReturning = (index, _, _) =>
                index == 2 ? Task.FromException(new InvalidOperationException("voice broke")) : Task.CompletedTask,
        };
        SpeechPlayback playback = Start(provider, [Doc("One.", "Two.", "Three.", "Four.")]);

        (_, short[] samples) = await ReadOnlyStreamAsync(playback);

        Assert.Equal([.. Clip(0), .. new short[(int)Math.Round(1.3 * 16000)], .. Clip(1)], samples);
        VoiceFailedException failed = await Assert.ThrowsAsync<VoiceFailedException>(() => playback.Completion.WaitAsync(Timeout));
        Assert.Equal(OneCoreVoice, failed.Voice);
        Assert.IsType<InvalidOperationException>(failed.InnerException);
    }

    // After a change while playing, the voice named is the one whose call failed, not the one selected first.
    [Fact]
    public async Task SynthesisFails_AfterAVoiceChange_NamesTheVoiceThatFailed()
    {
        // Paragraph two is held until the change, which drops Zira's call for it, and then fails.
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeProvider
        {
            BeforeReturning = async (_, ssml, cancellationToken) =>
            {
                if (ssml.Contains("Two."))
                {
                    // Zira's call can reach here after the change has both cancelled it and released
                    // the wait, which then returns at once; without the check it would fail as Zira.
                    await changed.Task.WaitAsync(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("voice broke");
                }
            },
        };
        SpeechPlayback playback = Start(provider, [Doc("One.", "Two.")]);
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        Voice other = new(VoiceEngine.OneCore, "mark", "Mark", "en-US");

        playback.ChangeVoice(other, new VoiceSettings());
        changed.SetResult();
        await ReadAllAsync(stream);

        VoiceFailedException failed = await Assert.ThrowsAsync<VoiceFailedException>(() => playback.Completion.WaitAsync(Timeout));
        Assert.Contains(provider.Calls, call => call.Voice == other);
        Assert.Equal(other, failed.Voice);
    }

    // Zira's call for paragraph two ignores the cancel a voice change sends it, as a SAPI5 call does, and
    // then fails. Its audio was dropped anyway, so reading carries on with the new voice and nothing fails.
    [Fact]
    public async Task DroppedCallThatFailsAfterAVoiceChange_IsIgnoredAndTheNewVoiceReadsOn()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeProvider
        {
            BeforeReturning = async (index, _, _) =>
            {
                if (index == 1)
                {
                    await release.Task;
                    throw new InvalidOperationException("voice broke after its cancel");
                }
            },
        };
        SpeechPlayback playback = Start(provider, [Doc("One.", "Two.")]);
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        await WaitUntil(() => provider.Calls.Count == 2);
        Voice other = new(VoiceEngine.OneCore, "mark", "Mark", "en-US");

        playback.ChangeVoice(other, new VoiceSettings());
        release.SetResult();
        short[] samples = await ReadAllAsync(stream);

        await playback.Completion.WaitAsync(Timeout);
        Assert.Equal(3, provider.Calls.Count);
        Assert.Equal(other, provider.Calls[2].Voice);
        Assert.Contains("Two.", provider.Calls[2].Ssml);
        Assert.Equal(FakeProvider.LevelOf(2), samples[^1]);
        Assert.Equal(new PlaybackParagraph(0, 1), stream.ParagraphAt(samples.Length - 1));
    }

    // A document still being read after the last one given: the stream waits at the end instead of
    // ending, and carries on into the document once it is added.
    [Fact]
    public async Task MoreDocumentsExpected_TheStreamWaitsAndCarriesOnIntoTheNextDocument()
    {
        var provider = new FakeProvider();
        SpeechPlayback playback = Start(provider, [Doc("One.")]);
        playback.MoreDocumentsExpected = true;
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        var samples = new List<short>();
        Task<int> waiting = ReadUntilItWaitsAsync(stream, samples);
        await Task.Delay(300);
        Assert.False(waiting.IsCompleted, "The stream ended with a document still to come.");
        Assert.Equal(Clip(0), samples);

        playback.AddDocument(Doc("Two."));
        playback.MoreDocumentsExpected = false;
        int count = await waiting.WaitAsync(Timeout);

        Assert.True(count > 0);
        short[] rest = await ReadAllAsync(stream);
        Assert.Equal(FakeProvider.LevelOf(1), rest[^1]);
        Assert.Equal(new PlaybackParagraph(1, 0), stream.ParagraphAt(samples.Count + count + rest.Length - 1));
    }

    // The document waited for couldn't be read: clearing the flag ends the stream there.
    [Fact]
    public async Task MoreDocumentsExpected_ClearedWithNothingAdded_EndsTheStream()
    {
        var provider = new FakeProvider();
        SpeechPlayback playback = Start(provider, [Doc("One.")]);
        playback.MoreDocumentsExpected = true;
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        Task<int> waiting = ReadUntilItWaitsAsync(stream, []);
        await Task.Delay(300);
        Assert.False(waiting.IsCompleted);

        playback.MoreDocumentsExpected = false;

        Assert.Equal(0, await waiting.WaitAsync(Timeout));
        await playback.Completion.WaitAsync(Timeout);
    }

    // Reads into samples until a read finds nothing ready, and returns that read, still waiting.
    private static async Task<int> ReadUntilItWaitsAsync(PlaybackStream stream, List<short> samples)
    {
        short[] buffer = new short[4096];
        while (true)
        {
            Task<int> read = stream.ReadAsync(buffer, CancellationToken.None);
            if (await Task.WhenAny(read, Task.Delay(200)) != read)
            {
                return await read;
            }

            int count = await read;
            if (count == 0)
            {
                return 0;
            }

            samples.AddRange(buffer.Take(count));
        }
    }

    private static SpeechPlayback Start(
        FakeProvider provider,
        IEnumerable<IReadOnlyList<DocumentBlock>> documents,
        PlaybackParagraph from = default,
        VoiceSettings? settings = null,
        CancellationToken cancellationToken = default) =>
        SpeechPlayback.Start(
            documents, from, _ => provider, OneCoreVoice, settings ?? new VoiceSettings(), cancellationToken);

    private static IReadOnlyList<DocumentBlock> Doc(params string[] paragraphs) => Doc(paragraphs.AsEnumerable());

    private static IReadOnlyList<DocumentBlock> Doc(IEnumerable<string> paragraphs) =>
        paragraphs.Select(text => new DocumentBlock(BlockKind.Paragraph, text)).ToList();

    private static short[] Clip(int callIndex) => Enumerable.Repeat(FakeProvider.LevelOf(callIndex), FakeProvider.ClipLength).ToArray();

    // For playback that stays on one engine: the one stream, read to its end, and then nothing after it.
    private static async Task<(PlaybackStream Stream, short[] Samples)> ReadOnlyStreamAsync(SpeechPlayback playback)
    {
        PlaybackStream stream = (await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout))!;
        short[] samples = await ReadAllAsync(stream);
        Assert.Null(await playback.NextStreamAsync(CancellationToken.None).WaitAsync(Timeout));
        return (stream, samples);
    }

    private static async Task<short[]> ReadAllAsync(PlaybackStream stream)
    {
        var all = new List<short>();
        short[] buffer = new short[4096];
        int count;
        while ((count = await stream.ReadAsync(buffer, CancellationToken.None).WaitAsync(Timeout)) > 0)
        {
            all.AddRange(buffer.Take(count));
        }

        return all.ToArray();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < Timeout, "Timed out waiting for synthesis.");
            await Task.Delay(10);
        }
    }

    // Each clip is ClipLength samples at one level well above the quiet threshold, with no quiet at its
    // ends, at the voice's engine's real rate. BeforeReturning holds a call back or fails it.
    private sealed class FakeProvider : IVoiceProvider
    {
        public const int ClipLength = 1000;
        public const int WordSample = 100;
        public const int SecondWordSample = 500;

        private readonly object callsLock = new();
        private readonly List<Call> calls = [];

        public sealed record Call(Voice Voice, string Ssml, double Rate);

        public Func<int, string, CancellationToken, Task>? BeforeReturning { get; init; }

        // Every clip then reports two words: its text's first 8 characters at WordSample and the 6
        // after the space at SecondWordSample, which is "Sentence" and "number" in the texts that use it.
        public bool ReportsWords { get; init; }

        public IReadOnlyList<Call> Calls
        {
            get
            {
                lock (callsLock)
                {
                    return calls.ToList();
                }
            }
        }

        public static short LevelOf(int callIndex) => (short)(1000 + (10 * callIndex));

        public static int CallOf(short level) => (level - 1000) / 10;

        public IReadOnlyList<Voice> ListVoices() => [OneCoreVoice, SapiVoice];

        public async Task<SpokenClip> SynthesizeSsmlAsync(
            Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken)
        {
            int index;
            lock (callsLock)
            {
                index = calls.Count;
                calls.Add(new Call(voice, ssml, speakingRate));
            }

            if (BeforeReturning is not null)
            {
                await BeforeReturning(index, ssml, cancellationToken);
            }

            int sampleRate = voice.Engine == VoiceEngine.OneCore ? 16000 : 22050;
            WordTiming[] words = ReportsWords ? [new(WordSample, 0, 8), new(SecondWordSample, 9, 6)] : [];
            short[] samples = Enumerable.Repeat(LevelOf(index), ClipLength).ToArray();
            return new SpokenClip(new MonoPcm(sampleRate, samples), words);
        }
    }
}
