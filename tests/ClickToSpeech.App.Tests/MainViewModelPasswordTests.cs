using ClickToSpeech.App.State;
using ClickToSpeech.App.ViewModels;
using ClickToSpeech.Tests.Shared;

namespace ClickToSpeech.App.Tests;

// A protected PDF in the list: the prompt, the row left out, and the reads going on around it, on real
// encrypted files. No voice is chosen, so no estimate is timed and the null engines are never reached.
public sealed class MainViewModelPasswordTests : IDisposable
{
    private const string Password = "pass word";
    private const string OwnerPassword = "owner word";

    private static readonly string[] Lines = ["The protected text, long enough to read as a paragraph of its own."];

    private readonly string folder = Directory.CreateTempSubdirectory("ClickToSpeechPasswordTests").FullName;
    private readonly List<string> asked = [];

    public void Dispose() => Directory.Delete(folder, recursive: true);

    // Catches the second read not getting the password, or the file being asked about twice.
    [Fact]
    public void Add_TheRightPassword_AsksOnceAndReadsTheText() => SingleThreadContext.Run(async () =>
    {
        string locked = WriteLocked("locked.pdf");
        MainViewModel viewModel = Answering(Password);

        await viewModel.AddFilesAsync([locked], []);

        Assert.Equal(["locked.pdf"], asked);
        DocumentItem item = Assert.Single(viewModel.Documents);
        Assert.False(item.IsLoading);
        Assert.Equal(Lines[0], Assert.Single(item.Blocks).Text);
        Assert.Empty(viewModel.SkippedItems);
        Assert.False(viewModel.HadProblemsThisSession());
    });

    // Catches the owner password being refused where the user's is accepted.
    [Fact]
    public void Add_TheOwnerPassword_ReadsTheText() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = Answering(OwnerPassword);

        await viewModel.AddFilesAsync([WriteLocked("locked.pdf")], []);

        Assert.True(Assert.Single(viewModel.Documents).HasText);
    });

    // Catches a wrong password asking again, leaving a row, or costing the other document.
    [Fact]
    public void Add_AWrongPassword_LeavesThePdfOutAndTheOtherDocumentRead() => SingleThreadContext.Run(async () =>
    {
        string plain = WriteText("plain.txt");
        MainViewModel viewModel = Answering("not it");

        await viewModel.AddFilesAsync([WriteLocked("locked.pdf"), plain], []);

        Assert.Equal(["locked.pdf"], asked);
        Assert.True(Assert.Single(viewModel.Documents).HasText);
        Assert.Equal([new SkippedItem("locked.pdf", SkipReason.WrongPassword)], viewModel.SkippedItems);
    });

    // Catches the window keeping the only document's folder and text after its row has gone.
    [Fact]
    public void Add_DeclinedOnTheOnlyDocument_ShowsTheEmptyState() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = Answering(null);

        await viewModel.AddFilesAsync([WriteLocked("locked.pdf")], []);

        Assert.Empty(viewModel.Documents);
        Assert.True(viewModel.ShowEmptyState);
        Assert.Null(viewModel.SelectedDocument);
        Assert.Null(viewModel.FolderPath);
        Assert.Equal([new SkippedItem("locked.pdf", SkipReason.NoPasswordGiven)], viewModel.SkippedItems);
    });

    // The launch path, which clears the undo stack and sets the title from the first file.
    [Fact]
    public void Load_DeclinedWithAnotherDocumentThere_ShowsThatDocument() => SingleThreadContext.Run(async () =>
    {
        string first = WriteLocked("a locked.pdf");
        string other = WriteText("b plain.txt");
        MainViewModel viewModel = Answering(null);

        await viewModel.LoadFilesAsync([first, other], []);

        Assert.Equal(other, Assert.Single(viewModel.Documents).SourcePath);
        Assert.Equal(other, viewModel.SelectedDocument?.SourcePath);
        Assert.Equal(folder, viewModel.FolderPath);
    });

    // Catches a missing callback throwing, and leaving the row reading for ever.
    [Fact]
    public void Add_NoCallback_SkipsAsNoPasswordGiven() => SingleThreadContext.Run(async () =>
    {
        var viewModel = new MainViewModel(null!, null!);

        await viewModel.AddFilesAsync([WriteLocked("locked.pdf")], []);

        Assert.Empty(viewModel.Documents);
        Assert.Equal([new SkippedItem("locked.pdf", SkipReason.NoPasswordGiven)], viewModel.SkippedItems);
    });

    // Catches an encrypted PDF being prompted for merely because it is encrypted.
    [Fact]
    public void Add_PermissionsOnly_OpensWithNoPrompt() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = Answering("never used");

        await viewModel.AddFilesAsync([WriteLocked("restricted.pdf", userPassword: "")], []);

        Assert.Empty(asked);
        Assert.True(Assert.Single(viewModel.Documents).HasText);
    });

    // AskPasswordAsync writes to the window's one dialog, so a second prompt at once would change the
    // file named on the first, and a prompt must be answered for the PDF it names.
    [Fact]
    public void Add_ThreeLockedPdfs_PromptsOneAtATimeEachForItsOwnFile() => SingleThreadContext.Run(async () =>
    {
        int open = 0;
        int mostOpen = 0;
        var viewModel = new MainViewModel(null!, null!, async name =>
        {
            asked.Add(name);
            mostOpen = Math.Max(mostOpen, ++open);
            await Task.Delay(50);
            open--;
            return Password;
        });

        await viewModel.AddFilesAsync([WriteLocked("a.pdf"), WriteLocked("b.pdf"), WriteLocked("c.pdf")], []);

        Assert.Equal(1, mostOpen);
        Assert.Equal(["a.pdf", "b.pdf", "c.pdf"], asked.Order());
        Assert.All(viewModel.Documents, item => Assert.True(item.HasText));
    });

    // Two reads at once are allowed, so holding a read's turn through a prompt would stall a plain
    // document behind two locked ones until they were answered.
    [Fact]
    public void Add_WhileAPromptIsOpen_OtherDocumentsAreRead() => SingleThreadContext.Run(async () =>
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainViewModel viewModel = AnsweringWith(answer);
        Task adding = viewModel.AddFilesAsync(
            [WriteLocked("a.pdf"), WriteLocked("b.pdf"), WriteText("c.txt"), WriteText("d.txt")], []);

        await WaitUntilAsync(() => viewModel.Documents.Where(item => item.FileName.EndsWith(".txt")).Count(item => item.HasText) == 2);

        // Not answered, so both PDFs are still being read, which is what keeps Save off.
        Assert.Single(asked);
        Assert.All(viewModel.Documents.Where(item => item.FileName.EndsWith(".pdf")), item => Assert.True(item.IsLoading));
        answer.SetResult(null);
        await adding;
    });

    // Gavin 2026-11-09: unlike a duplicate or an unsupported file, this document didn't reach the user.
    [Theory]
    [InlineData(null)]
    [InlineData("not it")]
    public void HadProblems_APasswordSkip_IsTrue(string? answer) => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = Answering(answer);

        await viewModel.AddFilesAsync([WriteLocked("locked.pdf"), WriteText("plain.txt")], []);

        Assert.True(viewModel.HadProblemsThisSession());
    });

    // The add has already reported its own skips by the time the prompt is answered.
    [Fact]
    public void Add_APasswordSkip_JoinsTheSkipsAlreadyReported() => SingleThreadContext.Run(async () =>
    {
        string plain = WriteText("plain.txt");
        MainViewModel viewModel = Answering(null);
        await viewModel.AddFilesAsync([plain], []);

        await viewModel.AddFilesAsync([plain, WriteLocked("locked.pdf"), WriteLocked("second.pdf")], []);

        Assert.Equal(3, viewModel.SkippedItems.Count);
        Assert.Equal(new SkippedItem("plain.txt", SkipReason.AlreadyAdded), viewModel.SkippedItems[0]);
        Assert.Equal(
            ["locked.pdf", "second.pdf"],
            viewModel.SkippedItems.Skip(1).Select(item => item.Name).Order());
        Assert.All(viewModel.SkippedItems.Skip(1), item => Assert.Equal(SkipReason.NoPasswordGiven, item.Reason));
    });

    // Catches a stopped document still prompting once the prompt ahead of it is answered.
    [Fact]
    public void Remove_ADocumentWaitingToPrompt_NeverPrompts() => SingleThreadContext.Run(async () =>
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainViewModel viewModel = AnsweringWith(answer);
        Task adding = viewModel.AddFilesAsync([WriteLocked("a.pdf"), WriteLocked("b.pdf")], []);
        await WaitUntilAsync(() => asked.Count == 1);
        string waiting = asked[0] == "a.pdf" ? "b.pdf" : "a.pdf";
        await Task.Delay(200);

        viewModel.RemoveSelected([viewModel.Documents.Single(item => item.FileName == waiting)]);
        answer.SetResult(Password);
        await adding;

        Assert.Single(asked);
        Assert.True(Assert.Single(viewModel.Documents).HasText);
        Assert.Empty(viewModel.SkippedItems);
    });

    // Catches an answer being acted on after the document was stopped: no second read, no skip.
    [Fact]
    public void Remove_DuringThePrompt_IgnoresTheAnswer() => SingleThreadContext.Run(async () =>
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainViewModel viewModel = AnsweringWith(answer);
        Task adding = viewModel.AddFilesAsync([WriteLocked("locked.pdf")], []);
        await WaitUntilAsync(() => asked.Count == 1);
        DocumentItem item = Assert.Single(viewModel.Documents);

        viewModel.RemoveSelected([item]);
        answer.SetResult(null);
        await adding;

        Assert.True(item.ReadWasStopped);
        Assert.Empty(viewModel.SkippedItems);
        Assert.False(viewModel.HadProblemsThisSession());
    });

    // The password isn't kept, so a stopped read that an undo restarts has to ask again.
    [Fact]
    public void RemoveThenUndo_AStoppedRead_AsksAgain() => SingleThreadContext.Run(async () =>
    {
        var first = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModel = new MainViewModel(null!, null!, name =>
        {
            asked.Add(name);
            return asked.Count == 1 ? first.Task : Task.FromResult<string?>(Password);
        });
        Task adding = viewModel.AddFilesAsync([WriteLocked("locked.pdf")], []);
        await WaitUntilAsync(() => asked.Count == 1);
        DocumentItem item = Assert.Single(viewModel.Documents);

        viewModel.RemoveSelected([item]);
        viewModel.Undo();
        first.SetResult(null);
        await adding;
        await WaitUntilAsync(() => !item.IsLoading);

        Assert.Equal(2, asked.Count);
        Assert.True(item.HasText);
    });

    // Closing the window mid-prompt: the read stays stopped, with no skip reported and no second prompt.
    [Fact]
    public void ShutDown_DuringThePrompt_StopsForGood() => SingleThreadContext.Run(async () =>
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainViewModel viewModel = AnsweringWith(answer);
        Task adding = viewModel.AddFilesAsync([WriteLocked("a.pdf"), WriteLocked("b.pdf")], []);
        await WaitUntilAsync(() => asked.Count == 1);
        await Task.Delay(200);

        viewModel.ShutDown();
        answer.SetResult(Password);
        await adding;

        Assert.Single(asked);
        Assert.Empty(viewModel.SkippedItems);
        Assert.All(viewModel.Documents, item => Assert.True(item.IsLoading));
    });

    // A sort recorded while the PDF was still listed: its undo would bring back a row nothing fills in.
    [Fact]
    public void Undo_OfASortMadeBeforeTheSkip_DoesNotBringThePdfBack() => SingleThreadContext.Run(async () =>
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainViewModel viewModel = AnsweringWith(answer);
        string plain = WriteText("plain.txt");
        Task adding = viewModel.AddFilesAsync([WriteLocked("locked.pdf"), plain], []);
        await WaitUntilAsync(() => asked.Count == 1);
        viewModel.ReverseOrder();

        answer.SetResult(null);
        await adding;
        viewModel.Undo();

        Assert.Equal(plain, Assert.Single(viewModel.Documents).SourcePath);
    });

    // A move's undo moved by index, which throws once the list is shorter than it was.
    [Fact]
    public void Undo_OfAMoveMadeBeforeTheSkip_DoesNotThrow() => SingleThreadContext.Run(async () =>
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainViewModel viewModel = AnsweringWith(answer);
        string plain = WriteText("plain.txt");
        Task adding = viewModel.AddFilesAsync([plain, WriteLocked("locked.pdf")], []);
        await WaitUntilAsync(() => asked.Count == 1);
        viewModel.MoveSelected([viewModel.Documents[1]], -1);

        answer.SetResult(null);
        await adding;
        viewModel.Undo();

        Assert.Equal(plain, Assert.Single(viewModel.Documents).SourcePath);
    });

    // The add's undo step was recorded before the read: it must only take away what is still there.
    [Fact]
    public void Undo_OfTheAddAfterASkip_RemovesTheOtherDocument() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = Answering(null);
        await viewModel.AddFilesAsync([WriteLocked("locked.pdf"), WriteText("plain.txt")], []);

        viewModel.Undo();

        Assert.Empty(viewModel.Documents);
        Assert.True(viewModel.ShowEmptyState);
    });

    // A protected scan reads through the prompt and OCR. Needs a Windows language with text recognition.
    [Fact]
    public void Add_AProtectedScan_ReachesOcrWithThePassword() => SingleThreadContext.Run(async () =>
    {
        using var scans = new ScannedPdfFixture();
        GrayPicture scan = await EncryptedPdfFixture.GrayFromPngAsync(
            await ScannedPdfFixture.RenderPngAsync(scans.WriteTypeset(
                ["Please find attached your building agreement documents for the project."])));
        string path = Path.Combine(folder, "scan.pdf");
        EncryptedPdfFixture.Write(path, PdfEncryption.Rc4, Password, OwnerPassword, new EncryptedPdfPage([], scan));
        MainViewModel viewModel = Answering(Password);

        await viewModel.AddFilesAsync([path], []);

        Assert.Equal(
            "Please find attached your building agreement documents for the project.",
            Assert.Single(Assert.Single(viewModel.Documents).Blocks).Text);
    });

    // AES-256 with nothing but scans: Windows can't recognise it, so the right password still gets nothing.
    [Fact]
    public void Add_AnAes256Scan_IsSkippedAsUnsupportedEncryption() => SingleThreadContext.Run(async () =>
    {
        string path = Path.Combine(folder, "strong.pdf");
        EncryptedPdfFixture.Write(
            path, PdfEncryption.Aes256, Password, OwnerPassword, new EncryptedPdfPage([], new GrayPicture(1, 1, [0])));
        MainViewModel viewModel = Answering(Password);

        await viewModel.AddFilesAsync([path], []);

        Assert.Empty(viewModel.Documents);
        Assert.Equal([new SkippedItem("strong.pdf", SkipReason.UnsupportedEncryption)], viewModel.SkippedItems);
        Assert.True(viewModel.HadProblemsThisSession());
    });

    private MainViewModel Answering(string? answer) =>
        new(null!, null!, name =>
        {
            asked.Add(name);
            return Task.FromResult(answer);
        });

    private MainViewModel AnsweringWith(TaskCompletionSource<string?> answer) =>
        new(null!, null!, name =>
        {
            asked.Add(name);
            return answer.Task;
        });

    private string WriteLocked(string name, string userPassword = Password)
    {
        string path = Path.Combine(folder, name);
        EncryptedPdfFixture.Write(path, PdfEncryption.Rc4, userPassword, OwnerPassword, new EncryptedPdfPage(Lines));
        return path;
    }

    private string WriteText(string name)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "Some text to read aloud.");
        return path;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < giveUp, "Timed out waiting.");
            await Task.Delay(20);
        }
    }
}
