using System.Text;
using ClickToSpeech.App.State;

namespace ClickToSpeech.App.Tests;

public sealed class LaunchSelectionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ClickToSpeech.App.Tests", Guid.NewGuid().ToString());

    public LaunchSelectionTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
    }

    private string WriteLines(string name, params string[] lines)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllLines(path, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    [Fact]
    public void ReadAndDeleteFromArgs_ListAndSkipped_ReadsBothInOrder()
    {
        string list = WriteLines("a.list", @"C:\Docs\Report.pdf", @"C:\Docs\Notes — draft.docx");
        string skipped = WriteLines("a.skipped", "photo.jpg");

        LaunchSelection selection = LaunchSelection.ReadAndDeleteFromArgs(["--list", list, "--skipped", skipped]);

        Assert.Equal([@"C:\Docs\Report.pdf", @"C:\Docs\Notes — draft.docx"], selection.FilePaths);
        Assert.Equal(["photo.jpg"], selection.SkippedNames);
    }

    [Fact]
    public void ReadAndDeleteFromArgs_DeletesBothTempFiles()
    {
        string list = WriteLines("b.list", @"C:\Docs\Report.pdf");
        string skipped = WriteLines("b.skipped", "photo.jpg");

        LaunchSelection.ReadAndDeleteFromArgs(["--list", list, "--skipped", skipped]);

        Assert.False(File.Exists(list));
        Assert.False(File.Exists(skipped));
    }

    [Fact]
    public void ReadAndDeleteFromArgs_ListOnly_HasNoSkippedNames()
    {
        string list = WriteLines("c.list", @"C:\Docs\Report.pdf");

        LaunchSelection selection = LaunchSelection.ReadAndDeleteFromArgs(["--list", list]);

        Assert.Equal([@"C:\Docs\Report.pdf"], selection.FilePaths);
        Assert.Empty(selection.SkippedNames);
    }

    [Fact]
    public void ReadAndDeleteFromArgs_ListFileMissing_IsUnreadableWithoutThrowing()
    {
        string missing = Path.Combine(_dir, "gone.list");

        LaunchSelection selection = LaunchSelection.ReadAndDeleteFromArgs(["--list", missing]);

        Assert.True(selection.ListUnreadable);
        Assert.Empty(selection.FilePaths);
        Assert.IsType<FileNotFoundException>(Assert.Single(selection.ReadFailures));
    }

    [Fact]
    public void ReadAndDeleteFromArgs_SkippedFileMissing_StillReadsList()
    {
        string list = WriteLines("d.list", @"C:\Docs\Report.pdf");
        string missing = Path.Combine(_dir, "gone.skipped");

        LaunchSelection selection = LaunchSelection.ReadAndDeleteFromArgs(["--list", list, "--skipped", missing]);

        Assert.False(selection.ListUnreadable);
        Assert.Equal([@"C:\Docs\Report.pdf"], selection.FilePaths);
        Assert.Empty(selection.SkippedNames);
        Assert.Single(selection.ReadFailures);
    }

    [Fact]
    public void ReadAndDeleteFromArgs_NoListArg_IsEmpty()
    {
        Assert.Same(LaunchSelection.Empty, LaunchSelection.ReadAndDeleteFromArgs([]));
    }

    [Fact]
    public void ReadAndDeleteFromArgs_ListFlagWithoutValue_IsEmpty()
    {
        Assert.Same(LaunchSelection.Empty, LaunchSelection.ReadAndDeleteFromArgs(["--list"]));
    }

    // Spec §6 M3's manual launch: paths typed after the exe, made absolute so the window title
    // and the readers get the real folder rather than the one the app started in.
    [Fact]
    public void ReadAndDeleteFromArgs_PathsWithoutList_AreTheDocumentsMadeAbsolute()
    {
        LaunchSelection selection = LaunchSelection.ReadAndDeleteFromArgs([@"C:\Docs\Report.pdf", "notes.txt"]);

        Assert.Equal(
            [@"C:\Docs\Report.pdf", Path.Combine(Environment.CurrentDirectory, "notes.txt")], selection.FilePaths);
        Assert.False(selection.ListUnreadable);
    }
}
