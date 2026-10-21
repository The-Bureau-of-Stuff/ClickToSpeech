using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Synthesis;

// Where each segment landed in the output, so a listener can jump straight to the joins.
// SilenceAdded is only what the joiner inserted; the pause heard also includes the engines' own
// quiet at the clips' ends.
public sealed record SegmentTiming(SpeechSegment Segment, TimeSpan Start, TimeSpan SilenceAdded);

public sealed record ConversionProgress(int SegmentsDone, int SegmentCount);

// Spec §4.4: document → extract → segment → synthesise each → concatenate PCM → encode once.
public static class SpeechConverter
{
    // Spec §4.4's "slightly lower rate" for headings: OneCore takes it as-is, SAPI5 rounds it to
    // one step of its integer scale.
    public const double HeadingRate = 0.9;

    public static async Task<IReadOnlyList<SegmentTiming>> ConvertToMp3Async(
        string documentPath,
        string mp3Path,
        IVoiceProvider provider,
        Voice voice,
        VoiceSettings settings,
        IProgress<ConversionProgress>? progress,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<SpeechSegment> segments = Segmenter.Split(DocumentReader.ReadBlocks(documentPath));
        if (segments.Count == 0)
        {
            throw new InvalidDataException($"'{Path.GetFileName(documentPath)}' has no text to read aloud.");
        }

        // Encoded beside the WAV and moved into place only when complete, so a failure or a cancel
        // never leaves a partial file at mp3Path, nor deletes one that was already there.
        string wavPath = AppTempFolder.NewFilePath(".wav");
        string partialMp3Path = AppTempFolder.NewFilePath(".mp3");
        try
        {
            var timings = new List<SegmentTiming>(segments.Count);
            using (var joiner = new SegmentJoiner(wavPath))
            {
                for (int index = 0; index < segments.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    SpeechSegment segment = segments[index];
                    double rate = segment.Kind == BlockKind.Heading ? settings.Rate * HeadingRate : settings.Rate;
                    MonoPcm clip = await provider.SynthesizeSsmlAsync(
                        voice, Ssml.ForText(segment.Text, voice.Language, settings.Pitch), rate, cancellationToken);
                    timings.Add(joiner.Append(segment, clip));
                    progress?.Report(new ConversionProgress(index + 1, segments.Count));
                }

                joiner.Complete();
            }

            await Mp3Encoder.EncodeAsync(wavPath, partialMp3Path, cancellationToken);
            File.Move(partialMp3Path, mp3Path, overwrite: true);
            return timings;
        }
        finally
        {
            File.Delete(wavPath);
            File.Delete(partialMp3Path);
        }
    }
}
