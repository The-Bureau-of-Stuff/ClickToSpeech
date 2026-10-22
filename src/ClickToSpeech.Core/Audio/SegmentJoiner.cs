using ClickToSpeech.Core.Synthesis;

namespace ClickToSpeech.Core.Audio;

// Appends each synthesised segment to one WAV with the pause JoinPauses sets for that join. The
// file takes the first segment's sample rate, so it is created on the first Append.
public sealed class SegmentJoiner(string wavPath) : IDisposable
{
    private WavFileWriter? writer;
    private SpeechSegment? previous;
    private int previousTrailingQuiet;
    private int? previousSentencePause;

    // The audio written so far, for progress.
    public TimeSpan Duration => writer?.Duration ?? TimeSpan.Zero;

    public SegmentTiming Append(SpeechSegment segment, MonoPcm clip)
    {
        writer ??= new WavFileWriter(wavPath, clip.SampleRate);

        int silence = 0;
        if (previous is not null)
        {
            int target = segment.ContinuesParagraph && previousSentencePause is int sentencePause
                ? sentencePause
                : (int)Math.Round(JoinPauses.Target(previous, segment).TotalSeconds * writer.SampleRate);
            int existingQuiet = previousTrailingQuiet + JoinPauses.LeadingQuietSamples(clip.Samples);
            silence = Math.Max(0, target - existingQuiet);
            writer.WriteSilence(silence);
        }

        ReadOnlySpan<short> audio = JoinPauses.WithoutTrailingZeros(clip.Samples);
        var timing = new SegmentTiming(segment, writer.Duration, TimeSpan.FromSeconds(silence / (double)writer.SampleRate));
        writer.Write(audio, clip.SampleRate);

        previous = segment;
        previousTrailingQuiet = JoinPauses.TrailingQuietSamples(audio);
        previousSentencePause = JoinPauses.SentencePauseSamples(audio, Segmenter.CountSentences(segment.Text));
        return timing;
    }

    public void Complete() =>
        (writer ?? throw new InvalidOperationException("No segment was appended.")).Complete();

    public void Dispose() => writer?.Dispose();
}
