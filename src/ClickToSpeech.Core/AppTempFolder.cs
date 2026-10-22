namespace ClickToSpeech.Core;

// The one place that names the app's temp folder (ported from ClickToSlideshow). The converter
// deletes its files when done; PruneStale clears what a crash or a killed process left behind.
public static class AppTempFolder
{
    public static readonly string Root = AppDataFolders.TempRoot;

    // Creates Root so callers can write to the returned path straight away.
    public static string NewFilePath(string extension)
    {
        Directory.CreateDirectory(Root);
        return Path.Combine(Root, $"{Guid.NewGuid()}{extension}");
    }

    // Spec §10's prune on launch, after ClickToSlideshow's OggAudioTranscoder.PruneStaleCache. By
    // age, because every window shares Root and another one may be converting right now; a
    // conversion writes its WAV a segment at a time, so a file in use is never a day old.
    // directory is only for tests.
    public static void PruneStale(TimeSpan maxAge, string? directory = null)
    {
        directory ??= Root;
        if (!Directory.Exists(directory))
        {
            return;
        }

        DateTime cutoff = DateTime.UtcNow - maxAge;
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still open somewhere; the next launch tries again.
            }
        }
    }
}
