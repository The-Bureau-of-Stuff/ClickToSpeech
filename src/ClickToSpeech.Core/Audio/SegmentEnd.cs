using ClickToSpeech.Core.Synthesis;

namespace ClickToSpeech.Core.Audio;

// What the join after a segment needs to know about its audio: the quiet it already ends with, and
// for a split paragraph the voice's own pause between sentences. Saving (SegmentJoiner) and playback
// (SpeechPlayback) both join through it, so listening pauses where the saved file does.
public sealed record SegmentEnd(SpeechSegment Segment, int SampleRate, int TrailingQuiet, int? SentencePause)
{
    // audio is the clip with its exact-zero padding already dropped.
    public static SegmentEnd Of(SpeechSegment segment, ReadOnlySpan<short> audio, int sampleRate) =>
        new(
            segment,
            sampleRate,
            JoinPauses.TrailingQuietSamples(audio),
            JoinPauses.SentencePauseSamples(audio, Segmenter.CountSentences(segment.Text)));

    // The silence to insert before next, in samples at its own rate. The quiet at both ends counts
    // toward the pause, so only the difference is added. Playback can change engine at a paragraph,
    // and so sample rate, so this end's figures are converted to next's rate.
    public int SilenceBefore(SpeechSegment next, ReadOnlySpan<short> nextClip, int sampleRate)
    {
        int target = next.ContinuesParagraph && SentencePause is int sentencePause
            ? AtRate(sentencePause, sampleRate)
            : (int)Math.Round(JoinPauses.Target(Segment, next).TotalSeconds * sampleRate);
        int existingQuiet = AtRate(TrailingQuiet, sampleRate) + JoinPauses.LeadingQuietSamples(nextClip);
        return Math.Max(0, target - existingQuiet);
    }

    private int AtRate(int samples, int sampleRate) =>
        sampleRate == SampleRate ? samples : (int)Math.Round(samples * (double)sampleRate / SampleRate);
}
