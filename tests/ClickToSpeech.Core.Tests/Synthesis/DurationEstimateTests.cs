using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Tests.Synthesis;

public class DurationEstimateTests
{
    private const int SampleRate = 1000;

    // One second of quiet before the speech, half a second after it, then the exact-zero padding
    // the engines end on, which SegmentJoiner drops and so must not count as quiet the join keeps.
    [Fact]
    public void Measure_SplitsTheClipIntoQuietAndSpeechPerCharacter()
    {
        short[] samples = [.. Repeat(10, 1000), .. Repeat(5000, 8000), .. Repeat(10, 500), .. Repeat(0, 300)];

        VoiceTiming timing = VoiceTiming.Measure([(new MonoPcm(SampleRate, samples), 80)]);

        Assert.Equal(TimeSpan.FromSeconds(1), timing.LeadingQuiet);
        Assert.Equal(TimeSpan.FromSeconds(0.5), timing.TrailingQuiet);
        Assert.Equal(0.1, timing.SecondsPerCharacter, precision: 9);
    }

    // 8 s of speech for 80 characters and 2 s for 20: 10 s over 100. The quiet at each end is the
    // clips' average, not their sum, since Of adds it once per join.
    [Fact]
    public void Measure_SeveralClips_PoolsTheSpeechAndAveragesTheQuiet()
    {
        short[] first = [.. Repeat(10, 1000), .. Repeat(5000, 8000), .. Repeat(10, 200)];
        short[] second = [.. Repeat(10, 500), .. Repeat(5000, 2000), .. Repeat(10, 600)];

        VoiceTiming timing = VoiceTiming.Measure([(new MonoPcm(SampleRate, first), 80), (new MonoPcm(SampleRate, second), 20)]);

        Assert.Equal(0.1, timing.SecondsPerCharacter, precision: 9);
        Assert.Equal(TimeSpan.FromSeconds(0.75), timing.LeadingQuiet);
        Assert.Equal(TimeSpan.FromSeconds(0.4), timing.TrailingQuiet);
    }

    // Gavin's Dorian Gray (2026-11-12): timed on its title lines and contents list, which the voice
    // reads three times slower a character than the prose, the book was estimated 34% long. Here the
    // fake voice reads each "CHAPTER n." line at 0.3 s a character and prose at 0.05 s, and the timing
    // must be the prose's.
    [Fact]
    public async Task MeasureAsync_OnTheSample_ATitlePageOfShortLines_DoesNotSetTheRate()
    {
        string prose = new('a', 300);
        IReadOnlyList<SpeechSegment> segments =
        [
            .. Enumerable.Range(1, 40).Select(n => new SpeechSegment(BlockKind.Paragraph, $"CHAPTER {n,2}.")),
            .. Enumerable.Range(0, 60).Select(_ => new SpeechSegment(BlockKind.Paragraph, prose)),
        ];
        var provider = new FakeProvider(ssml => ssml.Contains("CHAPTER") ? 3.0 : 15.0);

        VoiceTiming timing = await VoiceTiming.MeasureAsync(
            provider, FakeProvider.Voice, 1.0, DurationEstimate.SampleSegments(segments));

        Assert.Equal(0.05, timing.SecondsPerCharacter, precision: 9);
    }

    // 100 paragraphs of 100 characters: the stretches start at characters 2 000, 4 000, 6 000 and
    // 8 000, so at paragraphs 20, 40, 60 and 80, and take five each. Neither the opening nor the
    // last tenth, where a Project Gutenberg book puts its licence, is timed.
    [Fact]
    public void SampleSegments_TakesStretchesFromAcrossTheText()
    {
        SpeechSegment[] segments = Enumerable.Range(0, 100)
            .Select(n => new SpeechSegment(BlockKind.Paragraph, $"{n:D3}{new string('a', 97)}"))
            .ToArray();

        int[] expected = [20, 21, 22, 23, 24, 40, 41, 42, 43, 44, 60, 61, 62, 63, 64, 80, 81, 82, 83, 84];
        Assert.Equal(expected, DurationEstimate.SampleSegments(segments).Select(segment => int.Parse(segment.Text[..3])));
    }

    [Fact]
    public void SampleSegments_ShortDocument_TakesEveryParagraphAndNoHeading()
    {
        SpeechSegment[] segments =
        [
            new(BlockKind.Heading, "Heading"),
            new(BlockKind.Paragraph, "First."),
            new(BlockKind.Heading, "Another"),
            new(BlockKind.Paragraph, "Second."),
        ];

        Assert.Equal(["First.", "Second."], DurationEstimate.SampleSegments(segments).Select(segment => segment.Text));
    }

    // Heading read at 0.9x, then the after-heading pause, a paragraph, and a split piece of it
    // joined at the sentence pause.
    [Fact]
    public void Of_AddsSpeechAndTheJoinerPauses()
    {
        var timing = new VoiceTiming(0.1, TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.2));
        SpeechSegment[] segments =
        [
            new(BlockKind.Heading, "Title"),
            new(BlockKind.Paragraph, "Ten chars."),
            new(BlockKind.Paragraph, "Ten again.", ContinuesParagraph: true),
        ];

        double expected = 0.3 + (5 * 0.1 / 0.9) + JoinPauses.AfterHeading.TotalSeconds + 1.0
            + JoinPauses.BetweenSentences.TotalSeconds + 1.0;
        Assert.Equal(expected, DurationEstimate.Of(segments, timing).TotalSeconds, precision: 6);
    }

    // SegmentJoiner adds no silence where the clips' own quiet already exceeds the target, so the
    // pause heard is that quiet, not the shorter target.
    [Fact]
    public void Of_QuietLongerThanThePause_CountsTheQuiet()
    {
        var timing = new VoiceTiming(0.1, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        SpeechSegment[] segments = [new(BlockKind.Paragraph, "Ten chars."), new(BlockKind.Paragraph, "Ten again.")];

        Assert.Equal(2 + 1 + 2 + 1, DurationEstimate.Of(segments, timing).TotalSeconds, precision: 6);
    }

    [Fact]
    public void SampleSegments_NoParagraph_IsEmpty()
    {
        Assert.Empty(DurationEstimate.SampleSegments([new SpeechSegment(BlockKind.Heading, "Only a heading")]));
    }

    private static short[] Repeat(short value, int count) => Enumerable.Repeat(value, count).ToArray();

    // Speech at a constant level for secondsFor(ssml), with no quiet at either end.
    private sealed class FakeProvider(Func<string, double> secondsFor) : IVoiceProvider
    {
        public static readonly Voice Voice = new(VoiceEngine.OneCore, "fake", "Fake", "en-GB");

        public IReadOnlyList<Voice> ListVoices() => [Voice];

        public Task<SpokenClip> SynthesizeSsmlAsync(
            Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken) =>
            Task.FromResult(new SpokenClip(
                new MonoPcm(SampleRate, Repeat(5000, (int)Math.Round(secondsFor(ssml) * SampleRate))), []));
    }
}
