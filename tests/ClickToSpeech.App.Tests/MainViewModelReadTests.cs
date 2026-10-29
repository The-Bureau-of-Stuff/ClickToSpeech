using ClickToSpeech.App.ViewModels;
using ClickToSpeech.Tests.Shared;

namespace ClickToSpeech.App.Tests;

// Stopping and restarting a scan's OCR when its document is removed, put back, or the window closes,
// on a real two-page scan. No voice is chosen, so no estimate is timed and the null engines are never
// reached. Needs a Windows language with text recognition installed, as the app itself does.
public sealed class MainViewModelReadTests : IDisposable
{
    private static readonly string[] Lines =
    [
        "Please find attached your building agreement documents for the",
        "project. They need your signatures and initials where marked.",
    ];

    private readonly ScannedPdfFixture scans = new();

    public void Dispose() => scans.Dispose();

    // Undo before the stopped read has finished stopping: the read restarts itself.
    [Fact]
    public void RemoveThenUndo_BeforeTheReadHasStopped_ReadsTheDocument() => SingleThreadContext.Run(async () =>
    {
        var viewModel = new MainViewModel(null!, null!);
        Task adding = viewModel.AddFilesAsync([await WriteTwoPageScanAsync()], []);
        DocumentItem item = await ListedAsync(viewModel);

        viewModel.RemoveSelected([item]);
        viewModel.Undo();
        await adding;

        Assert.False(item.IsLoading);
        Assert.True(item.HasText);
    });

    // Undo after the read has stopped: the undo starts it again.
    [Fact]
    public void RemoveThenUndo_AfterTheReadHasStopped_ReadsTheDocument() => SingleThreadContext.Run(async () =>
    {
        var viewModel = new MainViewModel(null!, null!);
        Task adding = viewModel.AddFilesAsync([await WriteTwoPageScanAsync()], []);
        DocumentItem item = await ListedAsync(viewModel);

        viewModel.RemoveSelected([item]);
        await adding;
        Assert.True(item.IsLoading);
        viewModel.Undo();
        await WaitUntilAsync(() => !item.IsLoading);

        Assert.True(item.HasText);
    });

    // Closing the window stops every read with its document still listed; none may start again.
    [Fact]
    public void ShutDown_StopsTheReadForGood() => SingleThreadContext.Run(async () =>
    {
        var viewModel = new MainViewModel(null!, null!);
        Task adding = viewModel.AddFilesAsync([await WriteTwoPageScanAsync()], []);
        DocumentItem item = await ListedAsync(viewModel);

        viewModel.ShutDown();
        await adding;

        Assert.True(item.IsLoading);
        Assert.False(item.HasText);
    });

    private async Task<string> WriteTwoPageScanAsync()
    {
        byte[] page = await ScannedPdfFixture.RenderPngAsync(scans.WriteTypeset(Lines));
        return scans.WriteScan(page, page);
    }

    // The add looks at the disk off the UI thread (folders are expanded), so the row appears a moment
    // after the add starts; the read starts with it.
    private static async Task<DocumentItem> ListedAsync(MainViewModel viewModel)
    {
        await WaitUntilAsync(() => viewModel.Documents.Count > 0);
        return Assert.Single(viewModel.Documents);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(60);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < giveUp, "Timed out waiting for the read to finish.");
            await Task.Delay(50);
        }
    }
}
