using System.Runtime.InteropServices;

namespace ClickToSpeech.Core.Audio;

// Streams 16-bit mono PCM to disk, so a long document never sits in memory (spec §5: 100 minutes
// at 22 kHz is ~250 MB). The header is written with a zero length and patched by Complete.
public sealed class WavFileWriter : IDisposable
{
    private const int HeaderSize = 44;
    private const int SilenceChunkSamples = 8192;

    private readonly FileStream output;

    public WavFileWriter(string path, int sampleRate)
    {
        SampleRate = sampleRate;
        output = File.Create(path);
        output.Write(new byte[HeaderSize]);
    }

    public int SampleRate { get; }

    public long SamplesWritten { get; private set; }

    public TimeSpan Duration => TimeSpan.FromSeconds(SamplesWritten / (double)SampleRate);

    public void Write(ReadOnlySpan<short> samples, int sampleRate)
    {
        // One voice per file makes a mismatch a bug, not a case to resample (spec §4.3, decided at M1).
        if (sampleRate != SampleRate)
        {
            throw new InvalidDataException($"A segment arrived at {sampleRate} Hz in a {SampleRate} Hz file.");
        }

        output.Write(MemoryMarshal.AsBytes(samples));
        SamplesWritten += samples.Length;
    }

    public void WriteSilence(int sampleCount)
    {
        Span<short> silence = stackalloc short[SilenceChunkSamples];
        silence.Clear();
        for (int remaining = sampleCount; remaining > 0; remaining -= SilenceChunkSamples)
        {
            Write(silence[..Math.Min(remaining, SilenceChunkSamples)], SampleRate);
        }
    }

    public void Complete()
    {
        output.Position = 0;
        WavPcm.WriteHeader(output, SampleRate, channels: 1, SamplesWritten * 2);
        output.Flush();
    }

    public void Dispose() => output.Dispose();
}
