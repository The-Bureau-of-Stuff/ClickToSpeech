using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Tests.Synthesis;

public class SsmlTests
{
    // Document text with markup characters must reach the engine as text, not break the SSML.
    [Fact]
    public void ForText_EscapesMarkupCharactersInTheText()
    {
        string ssml = Ssml.ForText("Profit & loss <draft>", "en-GB");

        Assert.Contains("Profit &amp; loss &lt;draft&gt;</speak>", ssml);
        Assert.Contains("xml:lang='en-GB'", ssml);
    }

    // Medium is no prosody element at all, so the default output stays what M1 was tuned on.
    [Fact]
    public void ForText_MediumPitch_AddsNoProsody()
    {
        string ssml = Ssml.ForText("Hello.", "en-GB", VoicePitch.Medium);

        Assert.DoesNotContain("prosody", ssml);
        Assert.EndsWith("'en-GB'>Hello.</speak>", ssml);
    }

    // SAPI5 follows only the keywords, never a number, so the keyword is what has to be written.
    [Fact]
    public void ForText_HighPitch_WrapsTheEscapedTextInTheKeyword()
    {
        string ssml = Ssml.ForText("A & B", "en-GB", VoicePitch.XHigh);

        Assert.Contains("<prosody pitch='x-high'>A &amp; B</prosody></speak>", ssml);
    }
}
