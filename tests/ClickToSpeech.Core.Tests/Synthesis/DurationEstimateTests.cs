using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;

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

        VoiceTiming timing = VoiceTiming.Measure(new MonoPcm(SampleRate, samples), characterCount: 80);

        Assert.Equal(TimeSpan.FromSeconds(1), timing.LeadingQuiet);
        Assert.Equal(TimeSpan.FromSeconds(0.5), timing.TrailingQuiet);
        Assert.Equal(0.1, timing.SecondsPerCharacter, precision: 9);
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
    public void SampleText_TakesWholeParagraphsUntilLongEnoughAndSkipsHeadings()
    {
        string paragraph = new('a', 300);
        SpeechSegment[] segments =
        [
            new(BlockKind.Heading, "Heading"),
            new(BlockKind.Paragraph, paragraph),
            new(BlockKind.Paragraph, paragraph),
            new(BlockKind.Paragraph, "never reached"),
        ];

        Assert.Equal($"{paragraph} {paragraph}", DurationEstimate.SampleText(segments));
    }

    [Fact]
    public void SampleText_NoParagraph_IsNull()
    {
        Assert.Null(DurationEstimate.SampleText([new SpeechSegment(BlockKind.Heading, "Only a heading")]));
    }

    private static short[] Repeat(short value, int count) => Enumerable.Repeat(value, count).ToArray();
}
