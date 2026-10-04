using System.Security;

namespace ClickToSpeech.Core.Synthesis;

// Pauses are not written as <break> elements and heading rate is not <prosody>: one segment per
// block puts every pause at a join, where SegmentJoiner sets it exactly, and System.Speech ignores
// every numeric prosody rate (measured: "-10%", "0.9" and "-1" all left the duration unchanged),
// so rate is the engine's own setting instead.
public static class Ssml
{
    public static string ForText(string text, string language) =>
        $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='{SecurityElement.Escape(language)}'>" +
        $"{SecurityElement.Escape(text)}</speak>";
}
