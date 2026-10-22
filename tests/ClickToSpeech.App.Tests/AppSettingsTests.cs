using ClickToSpeech.App.State;
using ClickToSpeech.Core.Audio;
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
        var saved = new AppSettingsData(
            "Sapi5:CereVoice Heather",
            1.4,
            VoicePitch.XLow,
            SortOrder.DateModified,
            AudioFormat.M4a,
            AudioQuality.Standard,
            OutputGrouping.FilePerDocument,
            OutputLocation.BesideDocuments,
            FileNaming.Numbered);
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

    // A settings file written before the options panel existed must keep its voice, not reset to
    // defaults because fields are missing.
    [Fact]
    public void Load_FileWithoutTheSaveOptions_KeepsTheVoiceAndDefaultsTheOptions()
    {
        string path = TempFilePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            File.WriteAllText(path, """{"VoiceKey":"OneCore:zira","Rate":1.3,"Pitch":1,"LastSortOrder":1}""");

            Assert.Equal(
                new AppSettingsData("OneCore:zira", 1.3, VoicePitch.Low, SortOrder.DateModified),
                AppSettings.Load(path));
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
