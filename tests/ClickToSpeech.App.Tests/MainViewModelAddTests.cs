using ClickToSpeech.App.State;
using ClickToSpeech.App.ViewModels;

namespace ClickToSpeech.App.Tests;

// Adding from the +, the empty state's button or a drop: repeats skipped and reported, folders
// expanded, and which skips hold back the rating prompt. Real .txt files, since the add reads them;
// no voice is chosen, so no estimate is timed and the null engines are never reached.
public sealed class MainViewModelAddTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ClickToSpeechAddTests").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void AddFiles_AFileAlreadyListed_IsSkippedAsAlreadyAddedAndTheRestAdded() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        string notes = WriteText("notes.txt");
        var viewModel = new MainViewModel(null!, null!);
        await viewModel.AddFilesAsync([report], []);

        await viewModel.AddFilesAsync([report, notes], []);

        Assert.Equal([report, notes], viewModel.Documents.Select(item => item.SourcePath));
        Assert.Equal([new SkippedItem("report.txt", SkipReason.AlreadyAdded)], viewModel.SkippedItems);
    });

    // Windows paths ignore case, so a file picked once as Report.TXT and once as report.txt is one file.
    [Fact]
    public void AddFiles_TheSamePathInAnotherCase_IsADuplicate() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        var viewModel = new MainViewModel(null!, null!);
        await viewModel.AddFilesAsync([report], []);

        await viewModel.AddFilesAsync([report.ToUpperInvariant()], []);

        Assert.Single(viewModel.Documents);
        Assert.Equal(SkipReason.AlreadyAdded, Assert.Single(viewModel.SkippedItems).Reason);
    });

    // A folder dropped beside a file inside it brings that file twice in one add.
    [Fact]
    public void AddFiles_AFileRepeatedWithinOneAdd_IsAddedOnce() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        var viewModel = new MainViewModel(null!, null!);

        await viewModel.AddFilesAsync([report, folder], []);

        Assert.Single(viewModel.Documents);
        Assert.Equal([new SkippedItem("report.txt", SkipReason.AlreadyAdded)], viewModel.SkippedItems);
    });

    // Nothing is added, so there is no first document to show (added[0] would throw) and nothing to
    // undo: Undo must take back the earlier add instead.
    [Fact]
    public void AddFiles_EveryFileAlreadyListed_AddsNothingAndPushesNoUndoStep() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        string notes = WriteText("notes.txt");
        var viewModel = new MainViewModel(null!, null!);
        await viewModel.AddFilesAsync([report, notes], []);

        await viewModel.AddFilesAsync([notes, report], []);
        Assert.Equal(2, viewModel.Documents.Count);
        Assert.Equal(2, viewModel.SkippedItems.Count);

        viewModel.Undo();
        Assert.Empty(viewModel.Documents);
    });

    [Fact]
    public void AddFiles_AFolder_AddsTheDocumentsDirectlyInsideAndSkipsItsOtherFiles() => SingleThreadContext.Run(async () =>
    {
        string chapter2 = WriteText("chapter 2.txt");
        string chapter10 = WriteText("chapter 10.md");
        File.WriteAllText(Path.Combine(folder, "cover.png"), "");
        string inner = Directory.CreateDirectory(Path.Combine(folder, "drafts")).FullName;
        File.WriteAllText(Path.Combine(inner, "draft.txt"), "Not read: subfolders are ignored.");
        var viewModel = new MainViewModel(null!, null!);

        await viewModel.AddFilesAsync([folder], []);

        Assert.Equal([chapter2, chapter10], viewModel.Documents.Select(item => item.SourcePath));
        Assert.Equal([new SkippedItem("cover.png", SkipReason.CantBeRead)], viewModel.SkippedItems);
    });

    // Items a drop gives with no path on disk, such as a file inside a zip, are reported by name.
    [Fact]
    public void AddFiles_DroppedItemsWithNoPath_AreSkippedByName() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        var viewModel = new MainViewModel(null!, null!);

        await viewModel.AddFilesAsync([report], ["inside.zip.txt"]);

        Assert.Single(viewModel.Documents);
        Assert.Equal([new SkippedItem("inside.zip.txt", SkipReason.CantBeRead)], viewModel.SkippedItems);
    });

    // Gavin 2026-10-29: adding a file twice loses the user nothing, so it mustn't cost the rating prompt.
    [Fact]
    public void HadProblems_OnlyRepeatsSkipped_IsFalse() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        var viewModel = new MainViewModel(null!, null!);
        await viewModel.AddFilesAsync([report], []);

        await viewModel.AddFilesAsync([report], []);

        Assert.NotEmpty(viewModel.SkippedItems);
        Assert.False(viewModel.HadProblemsThisSession());
    });

    // Gavin 2026-10-31: rejecting a file the app doesn't read is not an error. Replaces the 2026-10-29
    // rule, under which this held the prompt back.
    [Fact]
    public void HadProblems_AnUnsupportedFileSkipped_IsFalse() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        string picture = Path.Combine(folder, "picture.png");
        File.WriteAllText(picture, "");
        var viewModel = new MainViewModel(null!, null!);

        await viewModel.AddFilesAsync([report, picture], []);

        Assert.Equal([new SkippedItem("picture.png", SkipReason.CantBeRead)], viewModel.SkippedItems);
        Assert.False(viewModel.HadProblemsThisSession());
    });

    // A document of a supported type that couldn't be read holds the prompt back for the session, so
    // removing its row afterwards doesn't clear it.
    [Fact]
    public void HadProblems_ASupportedDocumentThatCouldntBeRead_StaysTrueAfterItsRemoved() => SingleThreadContext.Run(async () =>
    {
        string missing = Path.Combine(folder, "gone.txt");
        var viewModel = new MainViewModel(null!, null!);
        await viewModel.AddFilesAsync([missing], []);
        Assert.True(viewModel.Documents[0].HasError);

        viewModel.RemoveSelected([viewModel.Documents[0]]);

        Assert.True(viewModel.HadProblemsThisSession());
    });

    // A dropped document with no path on disk is a supported type that couldn't be read, not a rejected one.
    [Fact]
    public void HadProblems_ADroppedDocumentWithNoPath_IsTrue() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        var viewModel = new MainViewModel(null!, null!);

        await viewModel.AddFilesAsync([report], ["inside a zip.docx"]);

        Assert.True(viewModel.HadProblemsThisSession());
    });

    [Fact]
    public void HadProblems_ADroppedItemOfAnUnsupportedTypeWithNoPath_IsFalse() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        var viewModel = new MainViewModel(null!, null!);

        await viewModel.AddFilesAsync([report], ["photo.heic"]);

        Assert.False(viewModel.HadProblemsThisSession());
    });

    // The shell extension can hand over a file twice: a folder and a file inside it both selected.
    [Fact]
    public void LoadFiles_AFileListedTwice_IsLoadedOnceAndReported() => SingleThreadContext.Run(async () =>
    {
        string report = WriteText("report.txt");
        var viewModel = new MainViewModel(null!, null!);

        await viewModel.LoadFilesAsync([report, report], []);

        Assert.Single(viewModel.Documents);
        Assert.Equal([new SkippedItem("report.txt", SkipReason.AlreadyAdded)], viewModel.SkippedItems);
        Assert.False(viewModel.HadProblemsThisSession());
    });

    private string WriteText(string name)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "Some text to read aloud.");
        return path;
    }
}
