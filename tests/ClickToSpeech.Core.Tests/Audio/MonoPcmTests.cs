using ClickToSpeech.Core.Audio;

namespace ClickToSpeech.Core.Tests.Audio;

public class MonoPcmTests
{
    [Fact]
    public void FromWav_StereoAudio_IsRejected()
    {
        using var wav = new MemoryStream();
        WavPcm.WriteHeader(wav, sampleRate: 16000, channels: 2, dataBytes: 8);
        wav.Write(new byte[8]);

        Assert.Throws<InvalidDataException>(() => MonoPcm.FromWav(wav.ToArray()));
    }

    // Engines have been seen declaring more data than they wrote; the samples stop at the bytes.
    [Fact]
    public void FromWav_DataLengthPastTheEnd_ReadsOnlyWhatIsThere()
    {
        using var wav = new MemoryStream();
        WavPcm.WriteHeader(wav, sampleRate: 16000, channels: 1, dataBytes: 1000);
        wav.Write([0x01, 0x00, 0xFF, 0xFF]);

        MonoPcm pcm = MonoPcm.FromWav(wav.ToArray());

        Assert.Equal([1, -1], pcm.Samples);
        Assert.Equal(16000, pcm.SampleRate);
    }

    // The preview plays this from memory; a wrong data length or offset would drop or garble audio.
    [Fact]
    public void ToWav_ReadsBackAsTheSameClip()
    {
        var clip = new MonoPcm(22050, [0, 1, -1, short.MaxValue, short.MinValue]);

        MonoPcm read = MonoPcm.FromWav(clip.ToWav());

        Assert.Equal(22050, read.SampleRate);
        Assert.Equal(clip.Samples, read.Samples);
    }
}
