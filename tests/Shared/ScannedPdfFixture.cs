using System.Runtime.InteropServices.WindowsRuntime;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ClickToSpeech.Tests.Shared;

// Makes scanned PDFs for the OCR tests, in a temp folder of its own: a page of text is written with
// PdfPig, rendered to a picture by Windows, and the picture alone put on a page, as a copier's scan
// is. Compiled into both test projects. Reading the scans needs a Windows language with text
// recognition installed, as the app itself does.
internal sealed class ScannedPdfFixture : IDisposable
{
    public static readonly PdfRectangle FullPage = new(0, 0, 595, 842);

    private readonly string folder = Path.Combine(Path.GetTempPath(), $"ScannedPdfFixture-{Guid.NewGuid()}");

    public ScannedPdfFixture() => Directory.CreateDirectory(folder);

    public string Folder => folder;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    // Each picture alone on an A4 page.
    public string WriteScan(params byte[][] pngs) => WriteScan(pngs, landscape: false);

    public string WriteScan(byte[] png, bool landscape) => WriteScan([png], landscape);

    // The page as a program writes it, with a text layer; rendered, it becomes the scan.
    public string WriteTypeset(string[] lines)
    {
        string path = Path.Combine(folder, $"typeset-{Guid.NewGuid()}.pdf");
        using var builder = new PdfDocumentBuilder();
        AddLines(builder.AddPage(PageSize.A4), builder.AddStandard14Font(Standard14Font.Helvetica), lines);
        File.WriteAllBytes(path, builder.Build());
        return path;
    }

    public static void AddLines(PdfPageBuilder page, PdfDocumentBuilder.AddedFont font, string[] lines)
    {
        for (int index = 0; index < lines.Length; index++)
        {
            page.AddText(lines[index], 12, new PdfPoint(60, 700 - index * 15), font);
        }
    }

    public static async Task<byte[]> RenderPngAsync(string pdfPath)
    {
        StorageFile file = await StorageFile.GetFileFromPathAsync(pdfPath);
        PdfDocument document = await PdfDocument.LoadFromFileAsync(file);
        using PdfPage page = document.GetPage(0);
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = 1240 });
        return await ReadAllBytesAsync(stream);
    }

    public static async Task<byte[]> TurnQuarterAsync(byte[] png)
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

    private static async Task<byte[]> ReadAllBytesAsync(IRandomAccessStream stream)
    {
        var bytes = new byte[stream.Size];
        stream.Seek(0);
        using Stream reader = stream.AsStreamForRead();
        await reader.ReadExactlyAsync(bytes);
        return bytes;
    }
}
