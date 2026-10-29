using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Tests.Synthesis;

// Preview must start on the first sentence, not after the whole paragraph (spec §5), and still
// play the whole paragraph with the chosen rate and pitch.
public sealed class SpeechPreviewTests
{
    private const int SampleRate = 16000;
    private static readonly Voice FakeVoice = new(VoiceEngine.Sapi5, "fake", "Fake", "en-US");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static readonly SpeechSegment Paragraph =
        new(BlockKind.Paragraph, "The first sentence is short. The second follows it. And a third.");

    [Fact]
    public async Task StartAsync_ReturnsWithTheFirstSentenceWhileTheRestIsStillBeingSynthesised()
    {
        var provider = new FakeProvider();

        SpeechPreview preview = await StartAsync(provider).WaitAsync(Timeout);

        Assert.Contains("<s>The first sentence is short.</s>", provider.Calls[0].Ssml);
        Assert.DoesNotContain("second", provider.Calls[0].Ssml);
        Assert.False(preview.Rest.IsCompleted);
        short[] buffer = new short[100];
        Assert.Equal(100, await preview.Samples.ReadAsync(buffer, CancellationToken.None).WaitAsync(Timeout));
        Assert.All(buffer, sample => Assert.Equal(FakeProvider.FirstLevel, sample));
    }

    // The engines pad each clip (OneCore ~740 ms after, ~250 ms before), so left alone the join was
    // about 1 s. It is cut to the voice's own pause between sentences, read from the rest: here the
    // first clip trails 0.75 s of quiet and the rest leads with 0.25 s, against a 0.3 s inner pause.
    // The two quiet runs differ in level so the expected samples pin how the pause is split: half
    // from the start of the tail, half from the end of the lead-in.
    [Fact]
    public async Task StartAsync_JoinIsTheVoicesOwnSentencePauseReadFromTheRest()
    {
        const int innerPause = 4800;
        short[] firstClip = [.. Level(1000, 8000), .. Level(100, 12000)];
        short[] restClip =
            [.. Level(200, 4000), .. Level(2000, 4000), .. new short[innerPause], .. Level(2000, 4000)];
        var provider = new FakeProvider(firstClip, restClip);
        SpeechPreview preview = await StartAsync(provider);

        provider.ReleaseRest();
        await preview.Rest.WaitAsync(Timeout);
        short[] all = await ReadAllAsync(preview.Samples);

        Assert.Equal(2, provider.Calls.Count);
        Assert.Contains("<s>The second follows it.</s><s>And a third.</s>", provider.Calls[1].Ssml);
        short[] expected =
        [
            .. Level(1000, 8000),
            .. Level(100, innerPause / 2),
            .. Level(200, innerPause / 2),
            .. Level(2000, 4000), .. new short[innerPause], .. Level(2000, 4000),
        ];
        Assert.Equal(expected, all);
        Assert.Equal(SampleRate, preview.SampleRate);
    }

    // The same join as above: the first sentence's 0.75 s tail and the rest's 0.25 s lead-in are cut to
    // 0.3 s, so the rest's audio moves by 8,000 + 4,800 - 4,000 samples. A word timed in the 1,600
    // samples of lead-in trimmed away starts where the rest's kept audio does, at 8,000 + 2,400 * 2.
    [Fact]
    public async Task StartAsync_TrimmedJoin_ShiftsTheRestsWordsByExactlyWhatTheJoinChanged()
    {
        short[] firstClip = [.. Level(1000, 8000), .. Level(100, 12000)];
        short[] restClip = [.. Level(200, 4000), .. Level(2000, 4000), .. new short[4800], .. Level(2000, 4000)];
        var provider = new FakeProvider(
            firstClip,
            restClip,
            firstWords: [new WordTiming(0, 4, 5)],
            restWords: [new WordTiming(1000, 0, 3), new WordTiming(4000, 22, 3)]);
        SpeechPreview preview = await StartAsync(provider);
        Assert.Equal([new WordTiming(0, 4, 5)], preview.Words);

        provider.ReleaseRest();
        await preview.Rest.WaitAsync(Timeout);

        // The rest's SSML text runs its sentences together, so "And" at 22 there is 23 in its own text.
        int theSecond = Paragraph.Text.IndexOf("The second", StringComparison.Ordinal);
        int and = Paragraph.Text.IndexOf("And", StringComparison.Ordinal);
        WordTiming[] expected = [new(0, 4, 5), new(10400, theSecond, 3), new(12800, and, 3)];
        Assert.Equal(expected, preview.Words);
    }

    // The rest starts with no quiet, so the first clip's tail carries the whole 0.3 s pause rather
    // than only its half, and no silence is added.
    [Fact]
    public async Task StartAsync_RestWithNoQuietLeadIn_TheFirstSentencesTailCarriesTheWholePause()
    {
        const int innerPause = 4800;
        short[] firstClip = [.. Level(1000, 8000), .. Level(100, 12000)];
        short[] restClip = [.. Level(2000, 4000), .. new short[innerPause], .. Level(2000, 4000)];
        var provider = new FakeProvider(firstClip, restClip);
        SpeechPreview preview = await StartAsync(provider);

        provider.ReleaseRest();
        await preview.Rest.WaitAsync(Timeout);
        short[] all = await ReadAllAsync(preview.Samples);

        short[] expected = [.. Level(1000, 8000), .. Level(100, innerPause), .. restClip];
        Assert.Equal(expected, all);
    }

    // The first clip ends with no quiet, so the rest's 0.25 s lead-in takes the whole share it has
    // rather than only half the 0.3 s pause, and silence makes up the 0.05 s left.
    [Fact]
    public async Task StartAsync_FirstSentenceWithNoQuietTail_TheRestsLeadInCoversItsShare()
    {
        const int innerPause = 4800;
        short[] restClip =
            [.. Level(100, 4000), .. Level(2000, 4000), .. new short[innerPause], .. Level(2000, 4000)];
        var provider = new FakeProvider(restClip: restClip);
        SpeechPreview preview = await StartAsync(provider);

        provider.ReleaseRest();
        await preview.Rest.WaitAsync(Timeout);
        short[] all = await ReadAllAsync(preview.Samples);

        short[] expected =
        [
            .. Level(FakeProvider.FirstLevel, FakeProvider.ClipLength),
            .. new short[800],
            .. restClip,
        ];
        Assert.Equal(expected, all);
    }

    // A rest of one sentence has no pause of its own to read, so the join takes JoinPauses'
    // BetweenSentences, the fallback conversion uses when it has none to read either.
    [Fact]
    public async Task StartAsync_RestOfOneSentence_JoinsWithTheFallbackPause()
    {
        var provider = new FakeProvider();
        SpeechPreview preview =
            await StartAsync(provider, new SpeechSegment(BlockKind.Paragraph, "One here. Two here."));

        provider.ReleaseRest();
        await preview.Rest.WaitAsync(Timeout);
        short[] all = await ReadAllAsync(preview.Samples);

        short[] expected =
        [
            .. Level(FakeProvider.FirstLevel, FakeProvider.ClipLength),
            .. new short[(int)(0.95 * SampleRate)],
            .. Level(FakeProvider.RestLevel, FakeProvider.ClipLength),
        ];
        Assert.Equal(expected, all);
    }

    [Theory]
    [InlineData(BlockKind.Paragraph, 1.5)]
    [InlineData(BlockKind.Heading, 1.5 * SpeechConverter.HeadingRate)]
    public async Task StartAsync_EveryPieceGetsTheRateAndPitch(BlockKind kind, double expectedRate)
    {
        var provider = new FakeProvider();
        SpeechPreview preview = await SpeechPreview.StartAsync(
            provider,
            FakeVoice,
            Paragraph with { Kind = kind },
            new VoiceSettings(1.5, VoicePitch.XHigh),
            CancellationToken.None);

        provider.ReleaseRest();
        await preview.Rest.WaitAsync(Timeout);

        Assert.Equal(2, provider.Calls.Count);
        Assert.All(provider.Calls, call =>
        {
            Assert.Equal(expectedRate, call.Rate, precision: 9);
            Assert.Contains("pitch='x-high'", call.Ssml);
        });
    }

    [Fact]
    public async Task StartAsync_OneSentence_SynthesisesOnceAndEndsAfterIt()
    {
        var provider = new FakeProvider();

        SpeechPreview preview =
            await StartAsync(provider, new SpeechSegment(BlockKind.Paragraph, "Only one sentence here."));

        Assert.Single(provider.Calls);
        Assert.True(preview.Rest.IsCompletedSuccessfully);
        Assert.Equal(FakeProvider.ClipLength, (await ReadAllAsync(preview.Samples).WaitAsync(Timeout)).Length);
    }

    // Stop mid-sentence: the rest's synthesis is cancelled and playback ends after what was queued.
    [Fact]
    public async Task StartAsync_CancelledDuringTheRest_EndsAfterTheFirstSentence()
    {
        var provider = new FakeProvider();
        using var cancellation = new CancellationTokenSource();
        SpeechPreview preview = await StartAsync(provider, cancellationToken: cancellation.Token);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preview.Rest.WaitAsync(Timeout));
        Assert.Equal(FakeProvider.ClipLength, (await ReadAllAsync(preview.Samples).WaitAsync(Timeout)).Length);
    }

    [Fact]
    public async Task StartAsync_RestFails_RestFaultsAndPlaybackEndsAfterTheFirstSentence()
    {
        var provider = new FakeProvider();
        SpeechPreview preview = await StartAsync(provider);

        provider.FailRest(new InvalidOperationException("engine failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => preview.Rest.WaitAsync(Timeout));
        Assert.Equal(FakeProvider.ClipLength, (await ReadAllAsync(preview.Samples).WaitAsync(Timeout)).Length);
    }

    // Joined as they are, samples at two rates would play the rest at the wrong speed and pitch.
    [Fact]
    public async Task StartAsync_RestAtAnotherSampleRate_RestFaultsAndPlaybackEndsAfterTheFirstSentence()
    {
        var provider = new FakeProvider(restSampleRate: 22050);
        SpeechPreview preview = await StartAsync(provider);

        provider.ReleaseRest();

        await Assert.ThrowsAsync<InvalidOperationException>(() => preview.Rest.WaitAsync(Timeout));
        Assert.Equal(FakeProvider.ClipLength, (await ReadAllAsync(preview.Samples).WaitAsync(Timeout)).Length);
    }

    private static Task<SpeechPreview> StartAsync(
        FakeProvider provider, SpeechSegment? segment = null, CancellationToken cancellationToken = default) =>
        SpeechPreview.StartAsync(provider, FakeVoice, segment ?? Paragraph, new VoiceSettings(), cancellationToken);

    private static short[] Level(short level, int count) => Enumerable.Repeat(level, count).ToArray();

    private static async Task<short[]> ReadAllAsync(PcmQueue queue)
    {
        var all = new List<short>();
        short[] buffer = new short[777];
        int count;
        while ((count = await queue.ReadAsync(buffer, CancellationToken.None)) > 0)
        {
            all.AddRange(buffer.Take(count));
        }

        return all.ToArray();
    }

    // The first call returns at once; the second waits until the test releases or fails it. By
    // default each clip is a constant level well above the quiet threshold, with no quiet at its
    // ends and no pause inside.
    private sealed class FakeProvider(
        short[]? firstClip = null,
        short[]? restClip = null,
        int restSampleRate = SampleRate,
        IReadOnlyList<WordTiming>? firstWords = null,
        IReadOnlyList<WordTiming>? restWords = null) : IVoiceProvider
    {
        public const int ClipLength = 8000;
        public const short FirstLevel = 1000;
        public const short RestLevel = 2000;

        private readonly short[] firstSamples = firstClip ?? Level(FirstLevel, ClipLength);
        private readonly short[] restSamples = restClip ?? Level(RestLevel, ClipLength);
        private readonly TaskCompletionSource rest = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<(string Ssml, double Rate)> Calls { get; } = [];

        public void ReleaseRest() => rest.TrySetResult();

        public void FailRest(Exception failure) => rest.TrySetException(failure);

        public IReadOnlyList<Voice> ListVoices() => [FakeVoice];

        public async Task<SpokenClip> SynthesizeSsmlAsync(
            Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken)
        {
            Calls.Add((ssml, speakingRate));
            if (Calls.Count == 1)
            {
                return new SpokenClip(new MonoPcm(SampleRate, firstSamples), firstWords ?? []);
            }

            await rest.Task.WaitAsync(cancellationToken);
            return new SpokenClip(new MonoPcm(restSampleRate, restSamples), restWords ?? []);
        }
    }
}
