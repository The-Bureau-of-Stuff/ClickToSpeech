using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Tests.Voices;

public class VoiceListTests
{
    private static Voice OneCore(string name, string language) =>
        new(VoiceEngine.OneCore, $"id-{name}", name, language);

    private static Voice Sapi(string name, string language) => new(VoiceEngine.Sapi5, name, name, language);

    // Microsoft's classic voices are installed in both engines; the list shows each once.
    [Fact]
    public void Merge_DesktopCopyOfAOneCoreVoice_KeepsOnlyTheOneCoreVoice()
    {
        IReadOnlyList<Voice> merged = VoiceList.Merge(
            [OneCore("Microsoft David", "en-US")], [Sapi("Microsoft David Desktop", "en-us")]);

        Voice voice = Assert.Single(merged);
        Assert.Equal(VoiceEngine.OneCore, voice.Engine);
    }

    // A third-party voice is the reason SAPI5 is enumerated at all (spec §4.3).
    [Fact]
    public void Merge_SapiVoiceWithNoOneCoreTwin_IsKept()
    {
        IReadOnlyList<Voice> merged = VoiceList.Merge(
            [OneCore("Microsoft David", "en-US")], [Sapi("CereVoice Heather", "en-GB")]);

        Assert.Equal(["CereVoice Heather", "Microsoft David"], merged.Select(voice => voice.Name));
    }

    [Fact]
    public void Merge_SameNameInAnotherLanguage_IsNotADuplicate()
    {
        IReadOnlyList<Voice> merged = VoiceList.Merge(
            [OneCore("Microsoft Zira", "en-US")], [Sapi("Microsoft Zira Desktop", "en-GB")]);

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void Merge_SortsByLanguageThenName()
    {
        IReadOnlyList<Voice> merged = VoiceList.Merge(
            [
                OneCore("Microsoft Zira", "en-US"),
                OneCore("Microsoft Hedda", "de-DE"),
                OneCore("Microsoft David", "en-US"),
            ],
            []);

        Assert.Equal(["Microsoft Hedda", "Microsoft David", "Microsoft Zira"], merged.Select(voice => voice.Name));
    }
}
