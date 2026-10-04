namespace ClickToSpeech.Core;

// The one place that names the app's temp folder (ported from ClickToSlideshow). The converter
// deletes its assembled WAV when done, so nothing sweeps Root itself; a crash mid-conversion can
// leave one orphaned file here until spec §10's launch-time prune exists.
internal static class AppTempFolder
{
    public static readonly string Root = AppDataFolders.TempRoot;

    // Creates Root so callers can write to the returned path straight away.
    public static string NewFilePath(string extension)
    {
        Directory.CreateDirectory(Root);
        return Path.Combine(Root, $"{Guid.NewGuid()}{extension}");
    }
}
