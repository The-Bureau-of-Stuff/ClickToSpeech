namespace ClickToSpeech.Core.Voices;

// SSML's five pitch keywords. Measured: SAPI5 ignores every numeric pitch ("+30%", "+5st",
// "-30%" left the voice unchanged) but follows the keywords, as OneCore does, so the keywords are
// the only scale both engines share.
public enum VoicePitch
{
    XLow,
    Low,
    Medium,
    High,
    XHigh,
}

// What the user sets on the voice panel. Rate is a multiple of the voice's normal speed.
public sealed record VoiceSettings(double Rate = 1.0, VoicePitch Pitch = VoicePitch.Medium);
