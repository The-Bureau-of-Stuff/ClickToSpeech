using System.Text.Json;
using ClickToSpeech.Core;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.App.State;

/// <summary>
/// The voice panel's last choices, the last-picked Sort order and the options panel, the app's
/// only persisted state. VoiceKey is <see cref="VoiceKeys.For"/>'s form; null means Windows' own
/// default voice.
/// </summary>
public sealed record AppSettingsData(
    string? VoiceKey = null,
    double Rate = 1.0,
    VoicePitch Pitch = VoicePitch.Medium,
    SortOrder LastSortOrder = SortOrder.NameNatural,
    AudioFormat OutputFormat = AudioFormat.Mp3,
    AudioQuality Quality = AudioQuality.Spoken,
    OutputGrouping Grouping = OutputGrouping.OneFile,
    OutputLocation Location = OutputLocation.Ask,
    FileNaming Naming = FileNaming.DocumentName);

// Ported from ClickToSlideshow.
public static class AppSettings
{
    private static readonly string DefaultFilePath = Path.Combine(AppDataFolders.LocalRoot, "settings.json");

    /// <summary>Best-effort: a missing or corrupt settings file returns defaults rather than throwing.</summary>
    public static AppSettingsData Load(string? filePath = null)
    {
        try
        {
            string path = filePath ?? DefaultFilePath;
            if (!File.Exists(path))
            {
                return new AppSettingsData();
            }

            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppSettingsData>(json) ?? new AppSettingsData();
        }
        catch (Exception)
        {
            return new AppSettingsData();
        }
    }

    /// <summary>Best-effort: a failed write is swallowed rather than interrupting shutdown.</summary>
    public static void Save(AppSettingsData data, string? filePath = null)
    {
        try
        {
            string path = filePath ?? DefaultFilePath;
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, JsonSerializer.Serialize(data));
        }
        catch (Exception)
        {
            // Untidy leftover/missing settings file is harmless — never block on it.
        }
    }
}
