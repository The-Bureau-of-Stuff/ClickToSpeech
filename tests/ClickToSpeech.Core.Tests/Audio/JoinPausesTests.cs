using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;

namespace ClickToSpeech.Core.Tests.Audio;

public class JoinPausesTests
{
    private static readonly SpeechSegment Heading = new(BlockKind.Heading, "H");
    private static readonly SpeechSegment Paragraph = new(BlockKind.Paragraph, "P");
    private static readonly SpeechSegment Continuation = new(BlockKind.Paragraph, "P", ContinuesParagraph: true);

    [Fact]
    public void Target_PicksThePauseForEachKindOfJoin()
    {
        Assert.Equal(JoinPauses.BetweenParagraphs, JoinPauses.Target(Paragraph, Paragraph));
        Assert.Equal(JoinPauses.BeforeHeading, JoinPauses.Target(Heading, Paragraph));
        Assert.Equal(JoinPauses.BeforeHeading, JoinPauses.Target(Heading, Heading));
        Assert.Equal(JoinPauses.AfterHeading, JoinPauses.Target(Paragraph, Heading));
        Assert.Equal(JoinPauses.BetweenSentences, JoinPauses.Target(Continuation, Paragraph));
    }

    [Fact]
    public void QuietSamples_CountOnlyBelowTheThresholdAtEachEnd()
    {
        short[] samples = [0, 12, -299, 300, 5, -4000, 299, 0, 0];

        Assert.Equal(3, JoinPauses.LeadingQuietSamples(samples));
        Assert.Equal(3, JoinPauses.TrailingQuietSamples(samples));
    }

    // Only exact zeros are padding; a low non-zero tail is still the decay of the last sound.
    [Fact]
    public void WithoutTrailingZeros_KeepsTheQuietDecay()
    {
        short[] samples = [500, 40, -3, 0, 0];

        Assert.Equal([500, 40, -3], JoinPauses.WithoutTrailingZeros(samples).ToArray());
    }

    [Fact]
    public void SentencePauseSamples_IsTheMedianOfTheLongestPausesOnePerSentenceEnd()
    {
        // Four sentences, so three sentence ends (900, 950, 1000) among two comma pauses (100, 200).
        short[] samples = Speech(Loud(50), Quiet(100), Loud(50), Quiet(900), Loud(50), Quiet(1000),
            Loud(50), Quiet(200), Loud(50), Quiet(950), Loud(50));

        Assert.Equal(950, JoinPauses.SentencePauseSamples(samples, sentenceCount: 4));
    }

    [Fact]
    public void SentencePauseSamples_OneSentence_HasNothingToMeasure()
    {
        Assert.Null(JoinPauses.SentencePauseSamples(Speech(Loud(50), Quiet(100), Loud(50)), sentenceCount: 1));
    }

    internal static short[] Loud(int count) => Enumerable.Repeat((short)5000, count).ToArray();

    internal static short[] Quiet(int count) => Enumerable.Repeat((short)20, count).ToArray();

    internal static short[] Speech(params short[][] parts) => parts.SelectMany(part => part).ToArray();
}
