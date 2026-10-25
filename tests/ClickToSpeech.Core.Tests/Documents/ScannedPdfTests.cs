using System.Runtime.InteropServices.WindowsRuntime;
using ClickToSpeech.Core.Documents;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ClickToSpeech.Core.Tests.Documents;

// End to end through Windows OCR. Each scan is made here: a page of text is written with PdfPig,
// rendered to a picture by Windows, and the picture alone put on a page, as a copier's scan is.
// Needs a Windows language with text recognition installed, as the app itself does.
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

    private readonly string folder = Path.Combine(Path.GetTempPath(), $"ScannedPdfTests-{Guid.NewGuid()}");

    public ScannedPdfTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task ReadBlocks_ScannedPage_ReadsItsTextAndReportsTheOnePageRecognised()
    {
        Assert.True(PdfReader.CanRecognizeText, "No Windows language with text recognition is installed.");
        string scan = WriteScan(await RenderPngAsync(WriteTypeset(LetterLines)));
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
        byte[] scannedPage = await RenderPngAsync(WriteTypeset(LetterLines));
        string mixed = Path.Combine(folder, "mixed.pdf");
        using (var builder = new PdfDocumentBuilder())
        {
            PdfPageBuilder page = builder.AddPage(PageSize.A4);
            AddLines(page, builder.AddStandard14Font(Standard14Font.Helvetica), TypesetLines);
            builder.AddPage(PageSize.A4).AddPng(scannedPage, FullPage);
            File.WriteAllBytes(mixed, builder.Build());
        }

        var reports = new List<RecognitionProgress>();
        IReadOnlyList<DocumentBlock> blocks = PdfReader.ReadBlocks(mixed, new SynchronousProgress<RecognitionProgress>(reports.Add));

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
        byte[] onItsSide = await TurnQuarterAsync(await RenderPngAsync(WriteTypeset(LetterLines)));
        string scan = WriteScan(onItsSide, landscape: true);

        Assert.Equal(string.Join(' ', LetterLines), Assert.Single(PdfReader.ReadBlocks(scan)).Text);
    }

    // Removing a document mid-read stops its OCR before the next page, not after the last.
    [Fact]
    public async Task ReadBlocks_CancelledAfterTheFirstPage_StopsBeforeTheSecond()
    {
        byte[] page = await RenderPngAsync(WriteTypeset(LetterLines));
        string scan = WriteScan(page, page);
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

    private static readonly PdfRectangle FullPage = new(0, 0, 595, 842);

    // Each picture alone on an A4 page, as a copier's scan is.
    private string WriteScan(params byte[][] pngs) => WriteScan(pngs, landscape: false);

    private string WriteScan(byte[] png, bool landscape) => WriteScan([png], landscape);

    private string WriteScan(byte[][] pngs, bool landscape)
    {
        string path = Path.Combine(folder, $"scan-{Guid.NewGuid()}.pdf");
        using var builder = new PdfDocumentBuilder();
        foreach (byte[] png in pngs)
        {
            builder.AddPage(PageSize.A4, isPortrait: !landscape)
                .AddPng(png, landscape ? new PdfRectangle(0, 0, 842, 595) : FullPage);
        }

        File.WriteAllBytes(path, builder.Build());
        return path;
    }

    // The page as a program writes it, with a text layer; rendered, it becomes the scan.
    private string WriteTypeset(string[] lines)
    {
        string path = Path.Combine(folder, $"typeset-{Guid.NewGuid()}.pdf");
        using var builder = new PdfDocumentBuilder();
        AddLines(builder.AddPage(PageSize.A4), builder.AddStandard14Font(Standard14Font.Helvetica), lines);
        File.WriteAllBytes(path, builder.Build());
        return path;
    }

    private static void AddLines(PdfPageBuilder page, PdfDocumentBuilder.AddedFont font, string[] lines)
    {
        for (int index = 0; index < lines.Length; index++)
        {
            page.AddText(lines[index], 12, new PdfPoint(60, 700 - index * 15), font);
        }
    }

    private static async Task<byte[]> RenderPngAsync(string pdfPath)
    {
        StorageFile file = await StorageFile.GetFileFromPathAsync(pdfPath);
        PdfDocument document = await PdfDocument.LoadFromFileAsync(file);
        using PdfPage page = document.GetPage(0);
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = 1240 });
        return await ReadAllBytesAsync(stream);
    }

    private static async Task<byte[]> TurnQuarterAsync(byte[] png)
    {
        using var source = new InMemoryRandomAccessStream();
        await source.WriteAsync(png.AsBuffer());
        source.Seek(0);
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(source);
        using var turned = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateForTranscodingAsync(turned, decoder);
        encoder.BitmapTransform.Rotation = BitmapRotation.Clockwise90Degrees;
        await encoder.FlushAsync();
        return await ReadAllBytesAsync(turned);
    }

    private static async Task<byte[]> ReadAllBytesAsync(IRandomAccessStream stream)
    {
        var bytes = new byte[stream.Size];
        stream.Seek(0);
        using Stream reader = stream.AsStreamForRead();
        await reader.ReadExactlyAsync(bytes);
        return bytes;
    }
}
