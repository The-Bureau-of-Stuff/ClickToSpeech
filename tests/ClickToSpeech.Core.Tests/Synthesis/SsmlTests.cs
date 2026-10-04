using ClickToSpeech.Core.Synthesis;

namespace ClickToSpeech.Core.Tests.Synthesis;

public class SsmlTests
{
    // Document text with markup characters must reach the engine as text, not break the SSML.
    [Fact]
    public void Speak_EscapesMarkupCharactersInTheText()
    {
        string ssml = Ssml.Speak("Profit & loss <draft>", "en-GB");

        Assert.Contains("Profit &amp; loss &lt;draft&gt;</speak>", ssml);
        Assert.Contains("xml:lang='en-GB'", ssml);
    }
}
