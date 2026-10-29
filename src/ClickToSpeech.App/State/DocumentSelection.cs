using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.App.State;

/// <summary>
/// What an add brings in: the documents it can read aloud and the names of what it can't. A folder
/// gives the files directly inside it, as the right-click menu does (ExplorerCommand.cpp's
/// ExpandFolder), so every route into the list agrees.
/// </summary>
public sealed record DocumentSelection(IReadOnlyList<string> FilePaths, IReadOnlyList<string> SkippedNames)
{
    public static bool IsSupported(string path) =>
        DocumentReader.SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // Touches the disk, so it runs off the UI thread: a share that has gone offline can block for
    // seconds. Not recursive: subfolders are ignored and not reported. A folder with no document
    // directly inside, or one that can't be listed, is skipped by its own name.
    public static DocumentSelection Expand(IEnumerable<string> paths)
    {
        var filePaths = new List<string>();
        var skippedNames = new List<string>();
        foreach (string path in paths)
        {
            if (!Directory.Exists(path))
            {
                if (IsSupported(path))
                {
                    filePaths.Add(path);
                }
                else
                {
                    skippedNames.Add(Path.GetFileName(path));
                }

                continue;
            }

            List<string> inside;
            try
            {
                inside = Directory.EnumerateFiles(path)
                    .OrderBy(file => Path.GetFileName(file), NaturalSortComparer.Instance)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                inside = [];
            }

            List<string> documents = inside.Where(IsSupported).ToList();
            if (documents.Count == 0)
            {
                // GetFileName returns "" for a drive root such as D:\, so the path stands in.
                string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
                skippedNames.Add(folderName.Length > 0 ? folderName : path);
                continue;
            }

            filePaths.AddRange(documents);
            skippedNames.AddRange(inside.Except(documents).Select(file => Path.GetFileName(file)));
        }

        return new DocumentSelection(filePaths, skippedNames);
    }
}
