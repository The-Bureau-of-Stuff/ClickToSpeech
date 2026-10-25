using ClickToSpeech.Core.Documents;
using ClickToSpeech.Tests.Shared;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace ClickToSpeech.Core.Tests.Documents;

// End to end through Windows OCR, on scans ScannedPdfFixture makes.
public sealed class ScannedPdfTests : IDisposable
{
    private static readonly string[] LetterLines =
    [
        "Please find attached your building agreement documents for the",
        "project. They need your signatures and initials where marked.",
    ];

    private static readonly string[] TypesetLines =
    [
        "This first page has a text layer of its own, written by the",
        "program that made the document, and needs no recognition.",
    ];

    private readonly ScannedPdfFixture scans = new();

    public void Dispose() => scans.Dispose();

    [Fact]
    public async Task ReadBlocks_ScannedPage_ReadsItsTextAndReportsTheOnePageRecognised()
    {
        Assert.True(PdfReader.CanRecognizeText, "No Windows language with text recognition is installed.");
        string scan = scans.WriteScan(await ScannedPdfFixture.RenderPngAsync(scans.WriteTypeset(LetterLines)));
        var reports = new List<RecognitionProgress>();

        IReadOnlyList<DocumentBlock> blocks =
            PdfReader.ReadBlocks(scan, new SynchronousProgress<RecognitionProgress>(reports.Add));

        Assert.Equal(string.Join(' ', LetterLines), Assert.Single(blocks).Text);
        Assert.Equal([new RecognitionProgress(1, 1)], reports);
    }

    // A typeset document with one scanned page (a signed form) is read whole, and only the scanned
    // page is recognised.
    [Fact]
    public async Task ReadBlocks_TypesetPageThenScannedPage_ReadsBothInOrder()
    {
        byte[] scannedPage = await ScannedPdfFixture.RenderPngAsync(scans.WriteTypeset(LetterLines));
        string mixed = Path.Combine(scans.Folder, "mixed.pdf");
        using (var builder = new PdfDocumentBuilder())
        {
            PdfPageBuilder page = builder.AddPage(PageSize.A4);
            ScannedPdfFixture.AddLines(page, builder.AddStandard14Font(Standard14Font.Helvetica), TypesetLines);
            builder.AddPage(PageSize.A4).AddPng(scannedPage, ScannedPdfFixture.FullPage);
            File.WriteAllBytes(mixed, builder.Build());
        }

        var reports = new List<RecognitionProgress>();
        IReadOnlyList<DocumentBlock> blocks =
            PdfReader.ReadBlocks(mixed, new SynchronousProgress<RecognitionProgress>(reports.Add));

        Assert.Equal(
            [string.Join(' ', TypesetLines), string.Join(' ', LetterLines)],
            blocks.Select(block => block.Text));
        Assert.Equal([new RecognitionProgress(1, 1)], reports);
    }

    // A landscape page scanned lying on its side. Read as it lies it is junk ("o 3 o a: 3 o 3"), with
    // no word of three letters, so it is read again a quarter turn round.
    [Fact]
    public async Task ReadBlocks_PageScannedOnItsSide_IsReadTurnedUpright()
    {
        byte[] upright = await ScannedPdfFixture.RenderPngAsync(scans.WriteTypeset(LetterLines));
        string scan = scans.WriteScan(await ScannedPdfFixture.TurnQuarterAsync(upright), landscape: true);

        Assert.Equal(string.Join(' ', LetterLines), Assert.Single(PdfReader.ReadBlocks(scan)).Text);
    }

    // Removing a document mid-read stops its OCR before the next page, not after the last.
    [Fact]
    public async Task ReadBlocks_CancelledAfterTheFirstPage_StopsBeforeTheSecond()
    {
        byte[] page = await ScannedPdfFixture.RenderPngAsync(scans.WriteTypeset(LetterLines));
        string scan = scans.WriteScan(page, page);
        using var cancellation = new CancellationTokenSource();
        var reports = new List<RecognitionProgress>();
        var progress = new SynchronousProgress<RecognitionProgress>(report =>
        {
            reports.Add(report);
            cancellation.Cancel();
        });

        Assert.Throws<OperationCanceledException>(() => PdfReader.ReadBlocks(scan, progress, cancellation.Token));
        Assert.Equal([new RecognitionProgress(1, 2)], reports);
    }
}
