using ClickToSpeech.App.State;

namespace ClickToSpeech.App.Tests;

// Folders expand one level, as the right-click menu's ExpandFolder does.
public sealed class DocumentSelectionTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ClickToSpeechSelectionTests").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Expand_AFolderWithNoDocumentsInside_IsSkippedByItsOwnName()
    {
        string empty = Directory.CreateDirectory(Path.Combine(folder, "Photos")).FullName;
        File.WriteAllText(Path.Combine(empty, "beach.jpg"), "");
        Directory.CreateDirectory(Path.Combine(empty, "Nested"));
        File.WriteAllText(Path.Combine(empty, "Nested", "inside.txt"), "");

        DocumentSelection selection = DocumentSelection.Expand([empty]);

        Assert.Empty(selection.FilePaths);
        Assert.Equal(["Photos"], selection.SkippedNames);
    }

    // Subfolders are neither read nor reported, so a folder of chapters with an "old" subfolder
    // doesn't list "old" as skipped.
    [Fact]
    public void Expand_AFolderWithDocuments_IgnoresItsSubfolders()
    {
        string chapter = Path.Combine(folder, "chapter.docx");
        File.WriteAllText(chapter, "");
        Directory.CreateDirectory(Path.Combine(folder, "old"));

        DocumentSelection selection = DocumentSelection.Expand([folder]);

        Assert.Equal([chapter], selection.FilePaths);
        Assert.Empty(selection.SkippedNames);
    }

    [Fact]
    public void Expand_FilesGivenDirectly_KeepTheirOrderAndUnsupportedOnesAreSkipped()
    {
        string b = Path.Combine(folder, "b.pdf");
        string a = Path.Combine(folder, "a.TXT");
        string picture = Path.Combine(folder, "c.png");

        DocumentSelection selection = DocumentSelection.Expand([b, picture, a]);

        Assert.Equal([b, a], selection.FilePaths);
        Assert.Equal(["c.png"], selection.SkippedNames);
    }
}
