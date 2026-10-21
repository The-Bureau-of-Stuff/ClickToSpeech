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
        string body = SecurityElement.Escape(text);
        if (pitch != VoicePitch.Medium)
        {
            body = $"<prosody pitch='{PitchKeyword(pitch)}'>{body}</prosody>";
        }

        return "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' " +
            $"xml:lang='{SecurityElement.Escape(language)}'>{body}</speak>";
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
