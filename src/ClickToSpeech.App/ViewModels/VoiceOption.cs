using System.Globalization;
using ClickToSpeech.App.State;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.App.ViewModels;

// One entry in the voice list: the voice, and its language and engine in words. The engine is
// tagged (spec §4.3) without its jargon: "Desktop" is the word Microsoft itself puts on its SAPI5
// voices.
public sealed class VoiceOption(Voice voice)
{
    public Voice Voice { get; } = voice;

    public string Name => Voice.Name;

    public string Detail => string.Format(
        AppStrings.Get("VoiceDetailFormat"),
        LanguageName(Voice.Language),
        AppStrings.Get(Voice.Engine == VoiceEngine.OneCore ? "VoiceEngineOneCoreText" : "VoiceEngineSapiText"));

    private static string LanguageName(string language)
    {
        try
        {
            return CultureInfo.GetCultureInfo(language).DisplayName;
        }
        catch (CultureNotFoundException)
        {
            return language;
        }
    }
}
