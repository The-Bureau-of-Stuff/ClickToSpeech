using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;

namespace ClickToSpeech.Core.Audio;

// Sets the pause at each segment join. Both engines pad every utterance with quiet at each end
// (measured: OneCore ~250 ms before and ~740 ms after, SAPI5 ~120 ms and ~780 ms), so the
// silence inserted is the target pause minus the quiet already there. The quiet is measured,
// never cut: below the threshold it is still the decay of the last sound, and only the exact-zero
// padding at the very end of a clip is dropped.
public static class JoinPauses
{
    // About -40 dBFS, the level both engines' pauses were measured at.
    public const int QuietThreshold = 300;

    // A paragraph needs to be heard as longer than the voice's pause between sentences (measured
    // 0.6 s for OneCore Zira, 0.9 s for SAPI5 David), and a heading as a clear break before it.
    // BetweenSentences is only the fallback for a split paragraph whose first piece is a single
    // sentence; otherwise the split matches the voice's own sentence pause (SentencePauseSamples).
    // The preview's join falls back to it too (SpeechPreview) when it has no sentence pause to read.
    public static readonly TimeSpan BetweenSentences = TimeSpan.FromSeconds(0.95);
    public static readonly TimeSpan BetweenParagraphs = TimeSpan.FromSeconds(1.3);
    public static readonly TimeSpan BeforeHeading = TimeSpan.FromSeconds(1.8);
    public static readonly TimeSpan AfterHeading = TimeSpan.FromSeconds(1.1);

    public static TimeSpan Target(SpeechSegment previous, SpeechSegment next) =>
        next.ContinuesParagraph ? BetweenSentences
        : next.Kind == BlockKind.Heading ? BeforeHeading
        : previous.Kind == BlockKind.Heading ? AfterHeading
        : BetweenParagraphs;

    // The voice's own pause between sentences, read from a clip of sentenceCount sentences: its
    // sentenceCount - 1 longest inner pauses are the sentence ends, the shorter ones are commas.
    // The median, so one long pause at a colon doesn't set it. Null when there is nothing to read.
    public static int? SentencePauseSamples(ReadOnlySpan<short> samples, int sentenceCount)
    {
        int start = LeadingQuietSamples(samples);
        int end = samples.Length - TrailingQuietSamples(samples);
        var pauses = new List<int>();
        int quietRun = 0;
        for (int index = start; index < end; index++)
        {
            if (Math.Abs((int)samples[index]) < QuietThreshold)
            {
                quietRun++;
                continue;
            }

            if (quietRun > 0)
            {
                pauses.Add(quietRun);
                quietRun = 0;
            }
        }

        List<int> sentenceEnds = pauses.OrderDescending().Take(sentenceCount - 1).Order().ToList();
        return sentenceEnds.Count == 0 ? null : sentenceEnds[sentenceEnds.Count / 2];
    }

    public static int LeadingQuietSamples(ReadOnlySpan<short> samples)
    {
        int index = 0;
        while (index < samples.Length && Math.Abs((int)samples[index]) < QuietThreshold)
        {
            index++;
        }

        return index;
    }

    public static int TrailingQuietSamples(ReadOnlySpan<short> samples)
    {
        int index = samples.Length;
        while (index > 0 && Math.Abs((int)samples[index - 1]) < QuietThreshold)
        {
            index--;
        }

        return samples.Length - index;
    }

    public static ReadOnlySpan<short> WithoutTrailingZeros(ReadOnlySpan<short> samples)
    {
        int end = samples.Length;
        while (end > 0 && samples[end - 1] == 0)
        {
            end--;
        }

        return samples[..end];
    }
}
