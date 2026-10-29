using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;

namespace ClickToSpeech.Core.Tests.Audio;

// The same-rate join is covered through SegmentJoinerTests; this is playback's change of engine.
public sealed class SegmentEndTests
{
    private static readonly SpeechSegment Paragraph = new(BlockKind.Paragraph, "One.");

    // A 0.1 s quiet tail at 16 kHz is 2205 samples at 22.05 kHz, not 1600: counted unconverted, the
    // pause after a switch to the other engine would come out short.
    [Fact]
    public void SilenceBefore_NextAtAnotherSampleRate_CountsTheTailAtTheNextRate()
    {
        short[] audio = [.. Enumerable.Repeat((short)2000, 800), .. Enumerable.Repeat((short)100, 1600)];
        SegmentEnd end = SegmentEnd.Of(Paragraph, audio, 16000);

        int silence = end.SilenceBefore(Paragraph, Enumerable.Repeat((short)2000, 10).ToArray(), 22050);

        Assert.Equal((int)Math.Round(1.3 * 22050) - 2205, silence);
    }
}
