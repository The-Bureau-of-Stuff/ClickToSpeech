namespace ClickToSpeech.App.State;

// Output file names (spec §4.5), ported from ClickToSlideshow's SaveFileNaming. Pure apart from
// ResolveCollision's File.Exists.
public static class OutputNaming
{
    // One document is named after itself. Several get a date stamp, as the siblings do, never a
    // name derived from a folder: a suggested name that matches a folder visible in the Save
    // picker makes it open that folder instead of saving (app-conventions.md → File pickers).
    public static string OneFileStem(IReadOnlyList<string> sourcePaths) =>
        sourcePaths.Count == 1
            ? Path.GetFileNameWithoutExtension(sourcePaths[0])
            : $"Speech_{DateTime.Now:yyyy-MM-dd}";

    // position is 1-based. Numbers are zero-padded to at least two digits, so "10" sorts after "09".
    public static string PerDocumentFileName(
        string sourcePath, int position, int documentCount, FileNaming naming, string extension)
    {
        string stem = Path.GetFileNameWithoutExtension(sourcePath);
        if (naming == FileNaming.Numbered)
        {
            int digits = Math.Max(2, documentCount.ToString().Length);
            stem = $"{position.ToString().PadLeft(digits, '0')} {stem}";
        }

        return stem + extension;
    }

    // Appends " (2)", " (3)", ... until desiredFileName doesn't collide. Used wherever no picker
    // has asked the user about overwriting, so an earlier conversion is never silently replaced.
    public static string ResolveCollision(string directory, string desiredFileName)
    {
        if (!File.Exists(Path.Combine(directory, desiredFileName)))
        {
            return desiredFileName;
        }

        string stem = Path.GetFileNameWithoutExtension(desiredFileName);
        string extension = Path.GetExtension(desiredFileName);
        for (int i = 2; ; i++)
        {
            string candidate = $"{stem} ({i}){extension}";
            if (!File.Exists(Path.Combine(directory, candidate)))
            {
                return candidate;
            }
        }
    }
}
