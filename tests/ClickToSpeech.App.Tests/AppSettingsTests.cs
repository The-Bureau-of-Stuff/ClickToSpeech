using ClickToSpeech.App.State;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.App.Tests;

// Ported from ClickToSlideshow, with this app's fields.
public class AppSettingsTests
{
    private static string TempFilePath() =>
        Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        AppSettingsData data = AppSettings.Load(TempFilePath());

        Assert.Equal(new AppSettingsData(), data);
        Assert.Equal(1.0, data.Rate);
        Assert.Null(data.VoiceKey);
    }

    // The enums must survive as what they were: a pitch read back as Medium, or a sort as Name,
    // would silently undo the user's choice every launch.
    [Fact]
    public void SaveThenLoad_RoundTripsEveryField()
    {
        string path = TempFilePath();
        var saved = new AppSettingsData("Sapi5:CereVoice Heather", 1.4, VoicePitch.XLow, SortOrder.DateModified);
        try
        {
            AppSettings.Save(saved, path);

            Assert.Equal(saved, AppSettings.Load(path));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        string path = TempFilePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(path, "not valid json {{{");

            Assert.Equal(new AppSettingsData(), AppSettings.Load(path));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }
}
