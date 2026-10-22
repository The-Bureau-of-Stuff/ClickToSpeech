namespace ClickToSpeech.Core.Tests;

public sealed class AppTempFolderTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"AppTempFolderTests-{Guid.NewGuid()}");

    public AppTempFolderTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    // Another window's conversion is writing to the same folder; only what nothing has touched
    // for longer than the limit may go.
    [Fact]
    public void PruneStale_DeletesOnlyFilesOlderThanTheLimit()
    {
        string stale = Path.Combine(folder, "stale.wav");
        string recent = Path.Combine(folder, "recent.wav");
        File.WriteAllBytes(stale, [1]);
        File.WriteAllBytes(recent, [1]);
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(recent, DateTime.UtcNow.AddHours(-23));

        AppTempFolder.PruneStale(TimeSpan.FromDays(1), folder);

        Assert.Equal([recent], Directory.GetFiles(folder));
    }

    [Fact]
    public void PruneStale_FileStillOpen_KeepsItAndDoesNotThrow()
    {
        string open = Path.Combine(folder, "open.wav");
        File.WriteAllBytes(open, [1]);
        File.SetLastWriteTimeUtc(open, DateTime.UtcNow.AddDays(-2));

        using (File.Open(open, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            AppTempFolder.PruneStale(TimeSpan.FromDays(1), folder);
        }

        Assert.Equal([open], Directory.GetFiles(folder));
    }
}
