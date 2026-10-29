using System.Security;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Synthesis;

// Pauses are not written as <break> elements and heading rate is not <prosody>: one segment per
// block puts every pause at a join, where SegmentJoiner sets it exactly, and System.Speech ignores
// every numeric prosody rate (measured: "-10%", "0.9" and "-1" all left the duration unchanged),
// so rate is the engine's own setting instead. Pitch is <prosody>, because neither engine has a
// setting both share; it left the clip's length unchanged in both (measured).
public static class Ssml
{
    public static string ForText(string text, string language, VoicePitch pitch = VoicePitch.Medium)
    {
        // Each sentence marked, so a voice that misreads a full stop ("Hyper-V.") still pauses there.
        string body = string.Concat(
            Segmenter.SplitSentences(text).Select(sentence => $"<s>{SecurityElement.Escape(sentence)}</s>"));
        if (pitch != VoicePitch.Medium)
        {
            body = $"<prosody pitch='{PitchKeyword(pitch)}'>{body}</prosody>";
        }

        return "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' " +
            $"xml:lang='{SecurityElement.Escape(language)}'>{body}</speak>";
    }

    // Takes words positioned in the text of ForText(text)'s SSML (SsmlText) back to text itself, which
    // still has the whitespace between sentences that ForText leaves out. A word reported several
    // times from one start (OneCore and Microsoft's SAPI voices give a number one cue per word spoken)
    // is kept once, at its first time, so a highlight doesn't light it again.
    public static IReadOnlyList<WordTiming> WordsInText(IReadOnlyList<WordTiming> words, string text)
    {
        string spoken = string.Concat(Segmenter.SplitSentences(text));
        var textIndexes = new int[spoken.Length];
        int at = 0;
        for (int index = 0; index < spoken.Length; index++)
        {
            while (text[at] != spoken[index])
            {
                at++;
            }

            textIndexes[index] = at++;
        }

        var mapped = new List<WordTiming>(words.Count);
        foreach (WordTiming word in words)
        {
            if (word.TextStart < 0 || word.TextStart >= spoken.Length || word.TextLength <= 0)
            {
                continue;
            }

            int start = textIndexes[word.TextStart];
            int end = textIndexes[Math.Min(word.TextStart + word.TextLength, spoken.Length) - 1] + 1;
            if (mapped.Count > 0 && mapped[^1].TextStart == start)
            {
                continue;
            }

            mapped.Add(word with { TextStart = start, TextLength = end - start });
        }

        return mapped;
    }

    private static string PitchKeyword(VoicePitch pitch) =>
        pitch switch
        {
            VoicePitch.XLow => "x-low",
            VoicePitch.Low => "low",
            VoicePitch.High => "high",
            VoicePitch.XHigh => "x-high",
            _ => "medium",
        };
}
