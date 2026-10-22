using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace ClickToSpeech.Core.Audio;

public enum AudioFormat
{
    Mp3,
    M4a,
    Wav,
}

// Spec §4.4's bitrate presets. Its third, Lossless, is the WAV format, which has no bitrate.
public enum AudioQuality
{
    Spoken,
    Standard,
}

public sealed record AudioEncoding(AudioFormat Format = AudioFormat.Mp3, AudioQuality Quality = AudioQuality.Spoken)
{
    public string Extension => Format switch
    {
        AudioFormat.M4a => ".m4a",
        AudioFormat.Wav => ".wav",
        _ => ".mp3",
    };
}

public static class AudioEncoder
{
    // One MediaTranscoder pass over the whole assembled WAV: encoding per segment and joining the
    // results leaves an audible seam at every join (spec §4.4). WAV is not passed here: the
    // assembled file already is one.
    public static async Task EncodeAsync(
        string wavPath, string outputPath, AudioEncoding encoding, CancellationToken cancellationToken)
    {
        StorageFile source = await StorageFile.GetFileFromPathAsync(wavPath);
        File.WriteAllBytes(outputPath, []);
        StorageFile destination = await StorageFile.GetFileFromPathAsync(outputPath);

        // The quality argument only seeds the profile; the bitrate below replaces its choice.
        MediaEncodingProfile profile = encoding.Format switch
        {
            AudioFormat.Mp3 => MediaEncodingProfile.CreateMp3(AudioEncodingQuality.Low),
            AudioFormat.M4a => MediaEncodingProfile.CreateM4a(AudioEncodingQuality.Low),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding), encoding.Format, "Only MP3 and M4A are encoded."),
        };
        profile.Audio.Bitrate = encoding.Quality == AudioQuality.Standard ? 128_000u : 64_000u;
        profile.Audio.ChannelCount = 1;

        PrepareTranscodeResult prepared = await new MediaTranscoder()
            .PrepareFileTranscodeAsync(source, destination, profile)
            .AsTask(cancellationToken);
        if (!prepared.CanTranscode)
        {
            throw new InvalidOperationException(
                $"The audio could not be encoded to {encoding.Format}: {prepared.FailureReason}.");
        }

        await prepared.TranscodeAsync().AsTask(cancellationToken);
    }
}
