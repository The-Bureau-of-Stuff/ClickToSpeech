using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace ClickToSpeech.Core.Audio;

public static class Mp3Encoder
{
    // Spec §4.4's "Spoken" preset, the default.
    private const uint SpokenBitrate = 64_000;

    // One MediaTranscoder pass over the whole assembled WAV: encoding per segment and joining the
    // MP3s leaves an audible seam at every join (spec §4.4).
    public static async Task EncodeAsync(string wavPath, string mp3Path, CancellationToken cancellationToken)
    {
        StorageFile source = await StorageFile.GetFileFromPathAsync(wavPath);
        File.WriteAllBytes(mp3Path, []);
        StorageFile destination = await StorageFile.GetFileFromPathAsync(mp3Path);

        MediaEncodingProfile profile = MediaEncodingProfile.CreateMp3(AudioEncodingQuality.Low);
        profile.Audio.Bitrate = SpokenBitrate;
        profile.Audio.ChannelCount = 1;

        PrepareTranscodeResult prepared = await new MediaTranscoder()
            .PrepareFileTranscodeAsync(source, destination, profile)
            .AsTask(cancellationToken);
        if (!prepared.CanTranscode)
        {
            throw new InvalidOperationException($"The audio could not be encoded to MP3: {prepared.FailureReason}.");
        }

        await prepared.TranscodeAsync().AsTask(cancellationToken);
    }
}
