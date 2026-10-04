using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using static ClickToSpeech.Core.Tests.Audio.JoinPausesTests;

namespace ClickToSpeech.Core.Tests.Audio;

public sealed class SegmentJoinerTests : IDisposable
{
    private const int SampleRate = 1000;

    private readonly string path = Path.Combine(Path.GetTempPath(), $"SegmentJoinerTests-{Guid.NewGuid()}.wav");

    public void Dispose() => File.Delete(path);

    // The pause heard is the quiet already at the clips' ends plus the silence inserted, so the
    // insert must make up only the difference. Exact-zero padding is dropped and doesn't count.
    [Fact]
    public void Append_ParagraphJoin_MakesTheQuietBetweenClipsEqualTheTarget()
    {
        short[] first = Speech(Quiet(100), Loud(200), Quiet(300), new short[400]);
        short[] second = Speech(Quiet(250), Loud(200), Quiet(50));

        using (var joiner = new SegmentJoiner(path))
        {
            joiner.Append(new SpeechSegment(BlockKind.Paragraph, "One."), new MonoPcm(SampleRate, first));
            SegmentTiming timing = joiner.Append(new SpeechSegment(BlockKind.Paragraph, "Two."), new MonoPcm(SampleRate, second));
            joiner.Complete();

            // 600 samples of the first clip after its zero padding is dropped, then 1300 - (300 + 250) of silence.
            Assert.Equal(TimeSpan.FromSeconds(1.35), timing.Start);
        }

        short[] joined = ReadSamples();
        int heard = QuietRunAfterFirstLoud(joined);
        Assert.Equal((int)(JoinPauses.BetweenParagraphs.TotalSeconds * SampleRate), heard);
        Assert.Equal(100 + 200 + 300 + (1300 - 550) + 250 + 200 + 50, joined.Length);
    }

    // A paragraph split for length must sound like any other sentence end in it, so the join takes
    // the voice's own sentence pause, measured from the piece before it, not a fixed figure.
    [Fact]
    public void Append_ContinuedParagraph_UsesTheVoicesOwnSentencePause()
    {
        short[] first = Speech(Loud(100), Quiet(620), Loud(100), Quiet(640), Loud(100), Quiet(10));
        short[] second = Speech(Quiet(10), Loud(100));

        using (var joiner = new SegmentJoiner(path))
        {
            joiner.Append(new SpeechSegment(BlockKind.Paragraph, "One. Two. Three."), new MonoPcm(SampleRate, first));
            joiner.Append(new SpeechSegment(BlockKind.Paragraph, "Four.", ContinuesParagraph: true), new MonoPcm(SampleRate, second));
            joiner.Complete();
        }

        short[] joined = ReadSamples();
        Assert.Equal(640, QuietRunBefore(joined, joined.Length - 100));
    }

    [Fact]
    public void Append_ClipAtAnotherSampleRate_Throws()
    {
        using var joiner = new SegmentJoiner(path);
        joiner.Append(new SpeechSegment(BlockKind.Paragraph, "One."), new MonoPcm(16000, Loud(10)));

        Assert.Throws<InvalidDataException>(() =>
            joiner.Append(new SpeechSegment(BlockKind.Paragraph, "Two."), new MonoPcm(22050, Loud(10))));
    }

    private short[] ReadSamples()
    {
        byte[] wav = File.ReadAllBytes(path);
        (int dataOffset, int dataLength, short channels, short bits, int sampleRate) = WavPcm.ParseHeader(wav);
        Assert.Equal((1, 16, SampleRate), (channels, bits, sampleRate));
        Assert.Equal(wav.Length - dataOffset, dataLength);
        return MonoPcm.FromWav(wav).Samples;
    }

    private static int QuietRunAfterFirstLoud(short[] samples)
    {
        int start = Array.FindIndex(samples, sample => sample >= JoinPauses.QuietThreshold);
        int quietStart = Array.FindIndex(samples, start, sample => sample < JoinPauses.QuietThreshold);
        int quietEnd = Array.FindIndex(samples, quietStart, sample => sample >= JoinPauses.QuietThreshold);
        return quietEnd - quietStart;
    }

    private static int QuietRunBefore(short[] samples, int loudStart)
    {
        int index = loudStart;
        while (index > 0 && samples[index - 1] < JoinPauses.QuietThreshold)
        {
            index--;
        }

        return loudStart - index;
    }
}
