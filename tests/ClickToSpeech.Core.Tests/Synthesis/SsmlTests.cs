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

        Assert.Contains("<s>Profit &amp; loss &lt;draft&gt;</s></speak>", ssml);
        Assert.Contains("xml:lang='en-GB'", ssml);
    }

    // OneCore Zira read "Hyper-V." as an initial and ran on into the next sentence with a 265 ms
    // gap, where an ordinary full stop gets 620 ms; marking the sentence restored it (measured).
    [Fact]
    public void ForText_MarksEachSentence()
    {
        string ssml = Ssml.ForText("You can use GPUs in Hyper-V. Hyper-V offers two ways.", "en-GB");

        Assert.Contains("<s>You can use GPUs in Hyper-V.</s><s>Hyper-V offers two ways.</s></speak>", ssml);
    }

    // Medium is no prosody element at all, so the default output stays what M1 was tuned on.
    [Fact]
    public void ForText_MediumPitch_AddsNoProsody()
    {
        string ssml = Ssml.ForText("Hello.", "en-GB", VoicePitch.Medium);

        Assert.DoesNotContain("prosody", ssml);
        Assert.EndsWith("'en-GB'><s>Hello.</s></speak>", ssml);
    }

    // SAPI5 follows only the keywords, never a number, so the keyword is what has to be written.
    [Fact]
    public void ForText_HighPitch_WrapsTheEscapedTextInTheKeyword()
    {
        string ssml = Ssml.ForText("A & B", "en-GB", VoicePitch.XHigh);

        Assert.Contains("<prosody pitch='x-high'><s>A &amp; B</s></prosody></speak>", ssml);
    }

    // The SSML's text is "One here.Two there." with no space between the sentences, so "Two" at 9
    // there is 10 in the text, and everything after the gap moves by one.
    [Fact]
    public void WordsInText_PutsBackTheSpaceBetweenSentences()
    {
        const string text = "One here. Two there.";
        WordTiming[] words = [new(0, 0, 3), new(50, 4, 5), new(90, 9, 3), new(120, 13, 6)];

        IReadOnlyList<WordTiming> mapped = Ssml.WordsInText(words, text);

        Assert.Equal([new(0, 0, 3), new(50, 4, 5), new(90, 10, 3), new(120, 14, 6)], mapped);
        Assert.Equal(
            ["One", "here.", "Two", "there."], mapped.Select(word => text.Substring(word.TextStart, word.TextLength)));
    }

    // OneCore read "7-3" as three words, each cue covering the whole token (spike): the highlight
    // lights it once, at the first cue's time.
    [Fact]
    public void WordsInText_RepeatedCuesForOneRange_GiveOneWord()
    {
        WordTiming[] words = [new(0, 0, 6), new(100, 7, 3), new(180, 7, 3), new(220, 7, 3), new(300, 11, 2)];

        IReadOnlyList<WordTiming> mapped = Ssml.WordsInText(words, "scored 7-3 at");

        Assert.Equal([new(0, 0, 6), new(100, 7, 3), new(300, 11, 2)], mapped);
    }
}
