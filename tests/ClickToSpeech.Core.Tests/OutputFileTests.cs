namespace ClickToSpeech.Core.Tests;

public sealed class OutputFileTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"OutputFileTests-{Guid.NewGuid()}");

    public OutputFileTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Place_TargetExists_ReplacesItAndLeavesTheFinishedFileAndNoSibling()
    {
        string finished = Path.Combine(folder, "finished.bin");
        string target = Path.Combine(folder, "target.mp3");
        File.WriteAllBytes(finished, [4, 5]);
        File.WriteAllBytes(target, [1, 2, 3]);

        OutputFile.Place(finished, target);

        Assert.Equal([4, 5], File.ReadAllBytes(target));
        Assert.Equal([finished, target], Directory.GetFiles(folder).Order());
    }

    // A target folder that has gone (a drive unplugged mid-conversion) fails the copy; nothing may
    // be left behind for the user to find.
    [Fact]
    public void Place_TargetFolderMissing_ThrowsAndLeavesNoSibling()
    {
        string finished = Path.Combine(folder, "finished.bin");
        File.WriteAllBytes(finished, [4, 5]);
        string target = Path.Combine(folder, "gone", "target.mp3");

        Assert.Throws<DirectoryNotFoundException>(() => OutputFile.Place(finished, target));

        Assert.Equal([finished], Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
    }
}
