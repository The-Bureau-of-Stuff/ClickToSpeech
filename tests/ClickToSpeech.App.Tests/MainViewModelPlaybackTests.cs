using ClickToSpeech.App.Playback;
using ClickToSpeech.App.ViewModels;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.App.Tests;

// Read aloud from the view model's side, with fake voices and a player that hears nothing: the test
// reads the stream the view model hands the player, as the MediaStreamSource would. Every fake clip is
// one level unique to its call, so a sample read says which call (voice, pitch) made it.
public sealed class MainViewModelPlaybackTests : IDisposable
{
    private static readonly Voice Zira = new(VoiceEngine.OneCore, "zira", "Zira", "en-US");
    private static readonly Voice Mark = new(VoiceEngine.OneCore, "mark", "Mark", "en-US");
    private static readonly Voice David = new(VoiceEngine.Sapi5, "david", "David", "en-US");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static readonly IReadOnlyList<DocumentBlock> FourParagraphs =
    [
        new(BlockKind.Paragraph, "Paragraph one."),
        new(BlockKind.Paragraph, "Paragraph two."),
        new(BlockKind.Paragraph, "Paragraph three."),
        new(BlockKind.Paragraph, "Paragraph four."),
    ];

    private readonly FakeProvider provider = new();
    private readonly FakePlayer player = new();
    private readonly string folder = Directory.CreateTempSubdirectory("ClickToSpeechPlaybackTests").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void PlayOrPause_WhilePlaying_PausesAndThenResumes() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        Assert.True(viewModel.IsPlaying);
        Assert.True(player.IsSounding);

        await viewModel.PlayOrPauseAsync();

        Assert.True(viewModel.IsPaused);
        Assert.False(player.IsSounding);

        await viewModel.PlayOrPauseAsync();

        Assert.False(viewModel.IsPaused);
        Assert.True(player.IsSounding);
        Assert.Single(player.Streams);
    });

    // Pause pressed while the first sentence is still being synthesised: there is nothing in the
    // player to pause yet, so the stream must arrive paused.
    [Fact]
    public void PlayOrPause_BeforeTheFirstStream_HoldsThePause() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        var synthesised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Ready = _ => synthesised.Task;
        _ = viewModel.PlayOrPauseAsync();
        await viewModel.PlayOrPauseAsync();
        Assert.True(viewModel.IsPaused);

        synthesised.SetResult();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        Assert.False(player.IsSounding);
        await viewModel.PlayOrPauseAsync();
        Assert.True(player.IsSounding);
    });

    // The same gap at a change of engine: Zira's stream has ended and David's, at another sample rate,
    // is still being synthesised when Pause is pressed.
    [Fact]
    public void PlayOrPause_WhileTheNextEnginesStreamIsMade_HoldsThePause() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        var davidSynthesised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Ready = voice => voice == David ? davidSynthesised.Task : Task.CompletedTask;
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        viewModel.SelectedVoice = viewModel.Voices.Single(option => option.Voice == David);
        player.RaiseStreamEnded();

        await viewModel.PlayOrPauseAsync();
        Assert.True(viewModel.IsPaused);
        davidSynthesised.SetResult();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        Assert.Equal(FakeProvider.SapiSampleRate, player.Streams[1].SampleRate);
        Assert.False(player.IsSounding);
    });

    // Next and Previous count from the paragraph the player is at. The reader has made the whole
    // document here, so counting from where it is would go past the end.
    [Fact]
    public void NextParagraph_WithTheReaderAhead_PlaysFromTheOneAfterThePlayers() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = await PlayWithThePlayerAtParagraphTwoAsync();

        _ = viewModel.NextParagraphAsync();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal(["Paragraph three.", "Paragraph four."], heard.Select(call => call.Paragraph).Distinct());
    });

    [Fact]
    public void PreviousParagraph_WithTheReaderAhead_PlaysFromTheOneBeforeThePlayers() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = await PlayWithThePlayerAtParagraphTwoAsync();

        _ = viewModel.PreviousParagraphAsync();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal(
            ["Paragraph one.", "Paragraph two.", "Paragraph three.", "Paragraph four."],
            heard.Select(call => call.Paragraph).Distinct());
    });

    [Fact]
    public void PreviousParagraph_OnTheFirst_RestartsIt() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        player.SamplePosition = 0;

        _ = viewModel.PreviousParagraphAsync();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal("Paragraph one.", heard[0].Paragraph);
    });

    // Past the last paragraph is the next document's first, which the carry-on task adds.
    [Fact]
    public void NextParagraph_OnTheLast_LeavesPlaybackAlone() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayFromParagraphAsync(3);
        await WaitUntilAsync(() => player.Streams.Count == 1);
        player.SamplePosition = 0;

        await viewModel.NextParagraphAsync();

        Assert.True(viewModel.IsPlaying);
        Assert.Single(player.Streams);
        Assert.Equal(0, player.StopCount);
    });

    // A removed document must not go on being read with no row left to say what is heard.
    [Fact]
    public void RemoveSelected_ThePlayingDocument_StopsPlayback() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.RemoveSelected([viewModel.Documents[0]]);

        Assert.False(viewModel.IsPlaying);
        Assert.Null(viewModel.Heard);
        Assert.Equal(0, await player.Streams[0].ReadAsync(new short[100], CancellationToken.None).WaitAsync(Timeout));
    });

    [Fact]
    public void RemoveSelected_AnotherDocument_PlaysOn() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        var other = new DocumentItem("other.txt");
        other.ApplyText(FourParagraphs);
        viewModel.Documents.Add(other);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.RemoveSelected([other]);

        Assert.True(viewModel.IsPlaying);
        Assert.Equal(0, player.StopCount);
    });

    [Fact]
    public void Undo_OfTheAddOfThePlayingDocument_StopsPlayback() => SingleThreadContext.Run(async () =>
    {
        string path = Path.Combine(folder, "added.txt");
        File.WriteAllText(path, "An added paragraph.");
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        await viewModel.AddFilesAsync([path], []);
        viewModel.SelectedDocument = viewModel.Documents[1];
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.Undo();

        Assert.Single(viewModel.Documents);
        Assert.False(viewModel.IsPlaying);
        Assert.Equal(1, player.StopCount);
    });

    // Stop cancels synthesis as well as the sound (Gavin 2026-10-29): the stream ends and the look-ahead
    // makes no further call.
    [Fact]
    public void StopPlayback_EndsTheStreamAndItsSynthesis() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.StopPlayback();
        int callsAtStop = provider.Calls.Count;

        Assert.False(viewModel.IsPlaying);
        Assert.Equal(1, player.StopCount);
        Assert.Equal(0, await player.Streams[0].ReadAsync(new short[100], CancellationToken.None).WaitAsync(Timeout));
        await Task.Delay(200);
        Assert.Equal(callsAtStop, provider.Calls.Count);
    });

    // The Play button must turn back from Pause once the document has been heard to its end.
    [Fact]
    public void StreamEnded_AfterTheLastParagraph_EndsPlayback() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        await ReadToEndAsync(player.Streams[0]);

        player.RaiseStreamEnded();
        await WaitUntilAsync(() => !viewModel.IsPlaying);

        Assert.Single(player.Streams);
    });

    // A save stops playback before it synthesises: calls are serialised per engine (spec §4.4).
    [Fact]
    public void Save_WhilePlaying_StopsPlaybackFirst() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        Assert.True(viewModel.CanSave);

        // Not awaited: the save goes on to its progress text, which reads the app's strings, and those
        // can't be loaded under the test host. Stopping comes before any of that.
        _ = viewModel.SaveOneFileAsync(Path.Combine(Path.GetTempPath(), "never-written.wav"), CancellationToken.None);

        Assert.False(viewModel.IsPlaying);
        Assert.Equal(1, player.StopCount);
        Assert.Equal(0, await player.Streams[0].ReadAsync(new short[100], CancellationToken.None).WaitAsync(Timeout));
    });

    // Paragraphs two to four are already synthesised with Zira when the voice changes; what is heard
    // after paragraph one must be Mark all the same.
    [Fact]
    public void VoiceChange_WhilePlaying_IsHeardFromTheNextParagraph() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        await WaitUntilAsync(() => provider.Calls.Count(call => call.Voice == Zira) >= 1 + SpeechPlayback.LookAhead);

        viewModel.SelectedVoice = viewModel.Voices.Single(option => option.Voice == Mark);
        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[0]);

        Assert.Equal(4, heard.Select(call => call.Paragraph).Distinct().Count());
        Assert.All(heard, call => Assert.Equal(call.Paragraph == "Paragraph one." ? Zira : Mark, call.Voice));
    });

    [Fact]
    public void PitchChange_WhilePlaying_IsHeardFromTheNextParagraph() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        await WaitUntilAsync(() => provider.Calls.Count >= 1 + SpeechPlayback.LookAhead);

        viewModel.Pitch = VoicePitch.High;
        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[0]);

        Assert.All(heard, call => Assert.Equal(call.Paragraph != "Paragraph one.", call.Ssml.Contains("pitch='high'")));
    });

    // The voice is timed on the long paragraph alone (DurationEstimate.SampleText stops past 500
    // characters), whose fake clip lasts 0.2 s a character and has no quiet. So the long paragraph is
    // 106.2 s, the short one 6 s, and both together that plus one paragraph pause. Once the player is
    // in the short one, only it is left.
    [Fact]
    public void TimeRemaining_CountsWhatIsLeftFromTheParagraphHeard() => SingleThreadContext.Run(async () =>
    {
        string longParagraph = string.Join(" ", Enumerable.Range(10, 14).Select(n => $"Sentence number {n} pads it out a bit."));
        string shortParagraph = "The short last one has thirty.";
        Assert.Equal(531, longParagraph.Length);
        Assert.Equal(30, shortParagraph.Length);
        provider.ClipLengthFor = ssml => ssml.Length > 500 ? 16000 * 531 / 5 : FakeProvider.ClipLength;
        MainViewModel viewModel = CreateViewModel(
            [new(BlockKind.Paragraph, longParagraph), new(BlockKind.Paragraph, shortParagraph)]);
        await WaitUntilAsync(() => viewModel.Documents[0].EstimatedDuration is not null);

        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        Assert.InRange(viewModel.TimeRemaining!.Value.TotalSeconds, 112.2, 115);

        PlaybackStream stream = player.Streams[0];
        long length = (await ReadToEndAsync(stream)).Count;
        player.SamplePosition = length - 1;
        Assert.Equal(1, stream.ParagraphAt(player.SamplePosition).Block);
        player.RaisePositionChanged();

        Assert.InRange(viewModel.TimeRemaining!.Value.TotalSeconds, 5.99, 6.01);
    });

    // The pane lights what the player is at, not what the reader has reached. A word stays lit to the
    // end of its paragraph's clip; the pause after it belongs to the next paragraph, lit with no word
    // until its first word starts.
    [Fact]
    public void Heard_FollowsTheWordAtThePlayersPosition() => SingleThreadContext.Run(async () =>
    {
        provider.ReportsWords = true;
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        DocumentItem document = viewModel.Documents[0];
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        List<short> samples = await ReadToEndAsync(player.Streams[0]);
        long one = ClipStart(samples, "Paragraph one.");
        long two = ClipStart(samples, "Paragraph two.");
        Assert.True(two > one + FakeProvider.ClipLength, "No pause between the paragraphs.");

        Assert.Equal(new HeardText(document, 0, 0, 9), HeardAt(viewModel, one + FakeProvider.WordSample));
        Assert.Equal(new HeardText(document, 0, 10, 3), HeardAt(viewModel, one + FakeProvider.ClipLength - 1));
        Assert.Equal(new HeardText(document, 1, 0, 0), HeardAt(viewModel, two - 1));
        Assert.Equal(new HeardText(document, 1, 0, 0), HeardAt(viewModel, two + FakeProvider.WordSample - 1));
        Assert.Equal(new HeardText(document, 1, 0, 9), HeardAt(viewModel, two + FakeProvider.WordSample));
        Assert.Equal(new HeardText(document, 1, 10, 3), HeardAt(viewModel, two + FakeProvider.SecondWordSample));
    });

    [Fact]
    public void Heard_AVoiceWithoutWords_LightsTheParagraphOnly() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        long two = ClipStart(await ReadToEndAsync(player.Streams[0]), "Paragraph two.");

        Assert.Equal(new HeardText(viewModel.Documents[0], 1, 0, 0), HeardAt(viewModel, two + FakeProvider.SecondWordSample));
    });

    // Paused keeps the word lit; Stop clears it (the PROGRESS note).
    [Fact]
    public void Heard_StaysLitWhilePausedAndIsClearedByStop() => SingleThreadContext.Run(async () =>
    {
        provider.ReportsWords = true;
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        long one = ClipStart(await ReadToEndAsync(player.Streams[0]), "Paragraph one.");
        HeardText? lit = HeardAt(viewModel, one + FakeProvider.SecondWordSample);
        Assert.Equal(new HeardText(viewModel.Documents[0], 0, 10, 3), lit);

        await viewModel.PlayOrPauseAsync();
        Assert.True(viewModel.IsPaused);
        Assert.Equal(lit, viewModel.Heard);

        viewModel.StopPlayback();
        Assert.Null(viewModel.Heard);
    });

    // Stopped, a click plays from the paragraph clicked, which is lit before any audio.
    [Fact]
    public void PlayFromParagraph_WhileStopped_StartsThere() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);

        _ = viewModel.PlayFromParagraphAsync(2);

        Assert.True(viewModel.IsPlaying);
        Assert.Equal(new HeardText(viewModel.Documents[0], 2, 0, 0), viewModel.Heard);
        await WaitUntilAsync(() => player.Streams.Count == 1);
        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[0]);
        Assert.Equal(["Paragraph three.", "Paragraph four."], heard.Select(call => call.Paragraph).Distinct());
    });

    // Playing, a click moves playback: the stream playing ends and its synthesis with it, and a new one
    // starts at the paragraph clicked, which may be behind the one playing.
    [Fact]
    public void PlayFromParagraph_WhilePlaying_MovesPlaybackThere() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayFromParagraphAsync(3);
        await WaitUntilAsync(() => player.Streams.Count == 1);

        _ = viewModel.PlayFromParagraphAsync(1);
        await WaitUntilAsync(() => player.Streams.Count == 2);

        Assert.Equal(1, player.StopCount);
        Assert.Equal(0, await player.Streams[0].ReadAsync(new short[100], CancellationToken.None).WaitAsync(Timeout));
        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal(
            ["Paragraph two.", "Paragraph three.", "Paragraph four."], heard.Select(call => call.Paragraph).Distinct());
    });

    // The whole document read into the first stream, as far ahead of the player as a reader can be,
    // with the player at the start of paragraph two.
    private async Task<MainViewModel> PlayWithThePlayerAtParagraphTwoAsync()
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        player.SamplePosition = ClipStart(await ReadToEndAsync(player.Streams[0]), "Paragraph two.");
        Assert.Equal(1, player.Streams[0].ParagraphAt(player.SamplePosition).Block);
        return viewModel;
    }

    private HeardText? HeardAt(MainViewModel viewModel, long samplePosition)
    {
        player.SamplePosition = samplePosition;
        player.RaisePositionChanged();
        return viewModel.Heard;
    }

    // Where in the stream's samples the clip synthesised for paragraph starts.
    private long ClipStart(List<short> samples, string paragraph)
    {
        IReadOnlyList<FakeProvider.Call> calls = provider.Calls;
        int start = samples.FindIndex(sample => sample != 0 && calls[FakeProvider.CallOf(sample)].Paragraph == paragraph);
        Assert.True(start >= 0, $"No clip for {paragraph}");
        return start;
    }

    // The voice is chosen after the document has text, as at launch, so the estimate is timed on it.
    private MainViewModel CreateViewModel(IReadOnlyList<DocumentBlock> blocks)
    {
        var viewModel = new MainViewModel(null!, null!, _ => provider, () => player)
        {
            Voices = [new VoiceOption(Zira), new VoiceOption(Mark), new VoiceOption(David)],
        };
        var document = new DocumentItem("document.txt");
        document.ApplyText(blocks);
        viewModel.Documents.Add(document);
        viewModel.SelectedDocument = document;
        viewModel.SelectedVoice = viewModel.Voices[0];
        return viewModel;
    }

    private static async Task<List<short>> ReadToEndAsync(PlaybackStream stream)
    {
        var samples = new List<short>();
        var buffer = new short[4096];
        int count;
        while ((count = await stream.ReadAsync(buffer, CancellationToken.None).WaitAsync(Timeout)) > 0)
        {
            samples.AddRange(buffer[..count]);
        }

        return samples;
    }

    // The calls whose audio the stream carried, in the order heard; the joins' silence is left out.
    private async Task<List<FakeProvider.Call>> HeardCallsAsync(PlaybackStream stream)
    {
        List<short> samples = await ReadToEndAsync(stream);
        IReadOnlyList<FakeProvider.Call> calls = provider.Calls;
        return samples
            .Where(sample => sample != 0)
            .Distinct()
            .Select(level => calls[FakeProvider.CallOf(level)])
            .ToList();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        DateTime giveUp = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < giveUp, "Timed out waiting.");
            await Task.Delay(10);
        }
    }

    private sealed class FakePlayer : IPlaybackPlayer
    {
        public event EventHandler? StreamEnded;

        public event EventHandler? PositionChanged;

        public List<PlaybackStream> Streams { get; } = [];

        // Whether the speakers would be playing: Play starts the stream, as MediaPlayer's does, so a
        // view model that says paused while this is true is the bug a test can see.
        public bool IsSounding { get; private set; }

        public int StopCount { get; private set; }

        public long SamplePosition { get; set; }

        public void Play(PlaybackStream stream, CancellationToken cancellationToken)
        {
            Streams.Add(stream);
            IsSounding = true;
        }

        public void Pause() => IsSounding = false;

        public void Resume() => IsSounding = Streams.Count > 0;

        public void Stop()
        {
            StopCount++;
            IsSounding = false;
        }

        public void Dispose()
        {
        }

        public void RaiseStreamEnded() => StreamEnded?.Invoke(this, EventArgs.Empty);

        public void RaisePositionChanged() => PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class FakeProvider : IVoiceProvider
    {
        public const int ClipLength = 1000;
        public const int SapiSampleRate = 22050;
        public const int WordSample = 100;
        public const int SecondWordSample = 500;

        private readonly object callsLock = new();
        private readonly List<Call> calls = [];

        // Paragraph is the call's text with the markup taken out, which is the paragraph's own text
        // for every paragraph here short enough to be one sentence.
        public sealed record Call(Voice Voice, string Ssml, string Paragraph);

        public Func<string, int> ClipLengthFor { get; set; } = _ => ClipLength;

        // Each call waits for the voice's task before it returns: a test holds a synthesis with it.
        public Func<Voice, Task> Ready { get; set; } = _ => Task.CompletedTask;

        // Every clip then reports two words: its first 9 characters at WordSample and the 3 after the
        // space at SecondWordSample, which is "Paragraph" and "one" in "Paragraph one.".
        public bool ReportsWords { get; set; }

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

        public static int CallOf(short level) => (level - 1000) / 10;

        public IReadOnlyList<Voice> ListVoices() => [Zira, Mark, David];

        // At the engine's own rate, so a change to David is a change of stream.
        public async Task<SpokenClip> SynthesizeSsmlAsync(
            Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken)
        {
            int index;
            lock (callsLock)
            {
                index = calls.Count;
                calls.Add(new Call(voice, ssml, string.Concat(SentencesOf(ssml))));
            }

            await Ready(voice).WaitAsync(cancellationToken);
            short level = (short)(1000 + (10 * index));
            short[] samples = Enumerable.Repeat(level, ClipLengthFor(ssml)).ToArray();
            WordTiming[] words = ReportsWords ? [new(WordSample, 0, 9), new(SecondWordSample, 10, 3)] : [];
            int sampleRate = voice.Engine == VoiceEngine.Sapi5 ? SapiSampleRate : 16000;
            return new SpokenClip(new MonoPcm(sampleRate, samples), words);
        }

        private static IEnumerable<string> SentencesOf(string ssml) =>
            ssml.Split("<s>").Skip(1).Select(part => part[..part.IndexOf("</s>", StringComparison.Ordinal)]);
    }
}
