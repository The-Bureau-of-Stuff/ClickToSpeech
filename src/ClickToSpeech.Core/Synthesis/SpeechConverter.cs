using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Synthesis;

// Where each segment landed in the output, so a listener can jump straight to the joins.
// SilenceAdded is only what the joiner inserted; the pause heard also includes the engines' own
// quiet at the clips' ends.
public sealed record SegmentTiming(SpeechSegment Segment, TimeSpan Start, TimeSpan SilenceAdded);

// Reported after each segment. AudioWritten is the length of the output so far, for spec §4.5's
// "12 min of 47 min".
public sealed record ConversionProgress(int SegmentsDone, int SegmentCount, TimeSpan AudioWritten);

// One file to write: the text it speaks, where it goes, and its tags.
public sealed record AudioOutput(IReadOnlyList<SpeechSegment> Segments, string Path, AudioTags Tags);

public sealed record ConvertedAudio(IReadOnlyList<SegmentTiming> Timings, TimeSpan Duration);

// Spec §4.4: segments → synthesise each → concatenate PCM → encode once → tag.
public static class SpeechConverter
{
    // Spec §4.4's "slightly lower rate" for headings: OneCore takes it as-is, SAPI5 rounds it to
    // one step of its integer scale.
    public const double HeadingRate = 0.9;

    // The preview reads at this rate too, so it sounds like the saved file.
    public static double RateFor(SpeechSegment segment, VoiceSettings settings) =>
        segment.Kind == BlockKind.Heading ? settings.Rate * HeadingRate : settings.Rate;

    // Everything is built in the temp folder and placed at output.Path only when complete, so a
    // failure or a cancel never leaves a partial file there, nor harms one that was already there.
    // Cancellation is checked between segments, so it takes effect within one (spec §5).
    public static async Task<ConvertedAudio> ConvertAsync(
        AudioOutput output,
        AudioEncoding encoding,
        IVoiceProvider provider,
        Voice voice,
        VoiceSettings settings,
        IProgress<ConversionProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (output.Segments.Count == 0)
        {
            throw new ArgumentException("There is no text to read aloud.", nameof(output));
        }

        string wavPath = AppTempFolder.NewFilePath(".wav");
        string encodedPath = AppTempFolder.NewFilePath(encoding.Extension);
        try
        {
            var timings = new List<SegmentTiming>(output.Segments.Count);
            TimeSpan duration;
            using (var joiner = new SegmentJoiner(wavPath))
            {
                for (int index = 0; index < output.Segments.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    SpeechSegment segment = output.Segments[index];
                    SpokenClip clip = await provider.SynthesizeSsmlAsync(
                        voice,
                        Ssml.ForText(segment.Text, voice.Language, settings.Pitch),
                        RateFor(segment, settings),
                        cancellationToken);
                    timings.Add(joiner.Append(segment, clip.Audio));
                    progress?.Report(new ConversionProgress(index + 1, output.Segments.Count, joiner.Duration));
                }

                joiner.Complete();
                duration = joiner.Duration;
            }

            string finishedPath = wavPath;
            if (encoding.Format != AudioFormat.Wav)
            {
                await AudioEncoder.EncodeAsync(wavPath, encodedPath, encoding, cancellationToken);
                finishedPath = encodedPath;
            }

            await output.Tags.WriteToAsync(finishedPath, encoding.Format);
            cancellationToken.ThrowIfCancellationRequested();
            OutputFile.Place(finishedPath, output.Path);
            return new ConvertedAudio(timings, duration);
        }
        finally
        {
            File.Delete(wavPath);
            File.Delete(encodedPath);
        }
    }
}
