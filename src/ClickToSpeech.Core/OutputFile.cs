namespace ClickToSpeech.Core;

// The family's save rule (app-conventions.md → Behaviour, ported from ClickTo: PDF): a finished
// file is copied to a temp file beside the target and renamed over it. The rename stays on one
// volume, so it is atomic; moving straight from the temp folder may cross volumes, and that move
// is a copy that can fail halfway after the old target is already gone.
public static class OutputFile
{
    public static void Place(string finishedPath, string targetPath)
    {
        string siblingPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(finishedPath, siblingPath);
            File.Move(siblingPath, targetPath, overwrite: true);
        }
        finally
        {
            File.Delete(siblingPath);
        }
    }
}
