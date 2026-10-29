using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Synthesis;

// Spec §5: preview starts playing within 800 ms. Synthesising the whole first paragraph before
// playing took 919 ms for RHVoice Bdl (0.7.11), so the first sentence is synthesised alone and can
// play while the rest of the paragraph is synthesised as one piece behind it. The join between them
// is the voice's own pause between sentences, read from the rest: left to the clips' padding, it was
// about 1 s, against 0.6 s within a sentence run (Gavin's call, 0.7.13). Unlike SegmentJoiner, this
// shortens the quiet at the join, keeping the end of the first sentence's quiet tail first.
public sealed class SpeechPreview
{
    private SpeechPreview(int sampleRate, PcmQueue samples, Task rest)
    {
        SampleRate = sampleRate;
        Samples = samples;
        Rest = rest;
    }

    public int SampleRate { get; }

    // The first sentence is already in it; the rest follows, and the queue completes after it.
    public PcmQueue Samples { get; }

    // Completes once the whole paragraph is queued; faults if the rest's synthesis failed.
    public Task Rest { get; }

    // Returns once the first sentence is ready to play.
    public static async Task<SpeechPreview> StartAsync(
        IVoiceProvider provider,
        Voice voice,
        SpeechSegment segment,
        VoiceSettings settings,
        CancellationToken cancellationToken)
    {
        double rate = SpeechConverter.RateFor(segment, settings);
        IReadOnlyList<string> sentences = Segmenter.SplitSentences(segment.Text);
        MonoPcm firstClip = await provider.SynthesizeSsmlAsync(
            voice, Ssml.ForText(sentences[0], voice.Language, settings.Pitch), rate, cancellationToken);

        var samples = new PcmQueue();
        short[] firstAudio = JoinPauses.WithoutTrailingZeros(firstClip.Samples).ToArray();
        if (sentences.Count == 1)
        {
            samples.Append(firstAudio);
            samples.Complete();
            return new SpeechPreview(firstClip.SampleRate, samples, Task.CompletedTask);
        }

        // The quiet tail is held back until the rest arrives, which decides how much of it to keep.
        int firstQuiet = JoinPauses.TrailingQuietSamples(firstAudio);
        samples.Append(firstAudio[..^firstQuiet]);
        string restText = string.Join(" ", sentences.Skip(1));
        Task restQueued = QueueRestAsync();
        return new SpeechPreview(firstClip.SampleRate, samples, restQueued);

        async Task QueueRestAsync()
        {
            try
            {
                MonoPcm restClip = await provider.SynthesizeSsmlAsync(
                    voice, Ssml.ForText(restText, voice.Language, settings.Pitch), rate, cancellationToken);
                if (restClip.SampleRate != firstClip.SampleRate)
                {
                    throw new InvalidOperationException(
                        $"The voice changed sample rate mid-paragraph ({firstClip.SampleRate} Hz, "
                        + $"then {restClip.SampleRate} Hz).");
                }

                short[] restAudio = JoinPauses.WithoutTrailingZeros(restClip.Samples).ToArray();
                // A rest of one sentence has no pause of the voice's own to read, so the join takes the
                // pause conversion falls back to for the same reason (Gavin's call, 0.7.13). The saved
                // file can differ: a short paragraph is synthesised whole, with the voice's own pause.
                int pause = JoinPauses.SentencePauseSamples(restAudio, Segmenter.CountSentences(restText))
                    ?? (int)Math.Round(JoinPauses.BetweenSentences.TotalSeconds * restClip.SampleRate);

                // Up to half the pause is the rest's lead-in, the remainder the first sentence's tail;
                // whichever side is short of quiet leaves its share to the other, then to silence.
                int restQuiet = JoinPauses.LeadingQuietSamples(restAudio);
                int tailKept = Math.Min(firstQuiet, pause - Math.Min(restQuiet, pause / 2));
                int leadKept = Math.Min(restQuiet, pause - tailKept);
                samples.Append(firstAudio[^firstQuiet..][..tailKept]);
                samples.Append(new short[pause - tailKept - leadKept]);
                samples.Append(restAudio[(restQuiet - leadKept)..]);
            }
            finally
            {
                // Ends the stream whether the rest arrived, failed or was cancelled, so a reader waiting
                // for more is released. On a failure the app stops playback at once and shows the error.
                samples.Complete();
            }
        }
    }
}
