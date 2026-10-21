using System.Runtime.InteropServices;

namespace ClickToSpeech.Core.Audio;

// 16-bit mono PCM, the only shape the pipeline joins: both engines produce it (M0), and SAPI5 is
// asked for it explicitly.
public sealed record MonoPcm(int SampleRate, short[] Samples)
{
    public static MonoPcm FromWav(byte[] wav)
    {
        (int dataOffset, int dataLength, short channels, short bitsPerSample, int sampleRate) = WavPcm.ParseHeader(wav);
        if (dataOffset < 0 || channels != 1 || bitsPerSample != 16)
        {
            throw new InvalidDataException(
                $"The voice produced {channels}-channel {bitsPerSample}-bit audio; only 16-bit mono can be joined.");
        }

        // The engine's declared length can overrun what it actually wrote.
        int available = Math.Min(dataLength, wav.Length - dataOffset);
        return FromRawBytes(sampleRate, wav.AsSpan(dataOffset, available));
    }

    public static MonoPcm FromRawBytes(int sampleRate, ReadOnlySpan<byte> pcm) =>
        new(sampleRate, MemoryMarshal.Cast<byte, short>(pcm[..(pcm.Length & ~1)]).ToArray());

    // For playing a clip straight from memory, as the voice preview does.
    public byte[] ToWav()
    {
        ReadOnlySpan<byte> pcm = MemoryMarshal.AsBytes(Samples.AsSpan());
        using var wav = new MemoryStream();
        WavPcm.WriteHeader(wav, SampleRate, channels: 1, pcm.Length);
        wav.Write(pcm);
        return wav.ToArray();
    }
}
