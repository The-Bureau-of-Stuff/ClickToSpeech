using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;
using WindowsPdfDocument = Windows.Data.Pdf.PdfDocument;
using WindowsPdfPage = Windows.Data.Pdf.PdfPage;
using WindowsPdfRenderOptions = Windows.Data.Pdf.PdfPageRenderOptions;

namespace ClickToSpeech.Core.Documents;

// Reads a PDF page that has no text, a scan or text drawn as shapes, with Windows' own offline OCR
// (Windows.Media.Ocr, as ClickTo: PDF uses). The page is rendered by Windows' PDF renderer, so a
// page rotated in the file is read upright. The engine reads the languages of the user's profile
// that have recognition installed; with none, there is no reader and the page stays empty.
//
// DocumentReader is synchronous and always runs off the UI thread, so each WinRT call is waited on.
internal sealed class ScannedPageReader(WindowsPdfDocument document, OcrEngine engine)
{
    // Page sizes are in DIPs (1/96 in). At this scale an A4 page renders about 2000 px wide before
    // display scaling, which read a letter's 10 pt text all but perfectly at 0.6 s a page.
    private const double RenderScale = 2.5;

    private const double PointsPerDip = 72.0 / 96.0;

    public static bool IsAvailable => OcrEngine.TryCreateFromUserProfileLanguages() is not null;

    public static ScannedPageReader? TryOpen(string path)
    {
        OcrEngine? engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null)
        {
            return null;
        }

        StorageFile file = Wait(StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)));
        return new ScannedPageReader(Wait(WindowsPdfDocument.LoadFromFileAsync(file)), engine);
    }

    public PdfPageBlocks ReadPage(int index, double bodySize)
    {
        using WindowsPdfPage page = document.GetPage((uint)index);
        using var rendered = new InMemoryRandomAccessStream();
        var options = new WindowsPdfRenderOptions { DestinationWidth = (uint)(page.Size.Width * RenderScale) };
        Wait(page.RenderToStreamAsync(rendered, options));
        BitmapDecoder decoder = Wait(BitmapDecoder.CreateAsync(rendered));

        // Display scaling enlarges the render; the engine refuses an image over its limit.
        uint longestSide = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
        double shrink = Math.Min(1, OcrEngine.MaxImageDimension / (double)longestSide);
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)(decoder.PixelWidth * shrink),
            ScaledHeight = (uint)(decoder.PixelHeight * shrink),
        };
        using SoftwareBitmap bitmap = Wait(decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage));
        OcrResult result = Wait(engine.RecognizeAsync(bitmap));

        List<OcrTextLine> lines = result.Lines
            .Where(line => line.Words.Count > 0)
            .Select(line => new OcrTextLine(
                line.Text,
                line.Words.Min(word => word.BoundingRect.X),
                line.Words.Min(word => word.BoundingRect.Y),
                line.Words.Max(word => word.BoundingRect.X + word.BoundingRect.Width),
                line.Words.Max(word => word.BoundingRect.Y + word.BoundingRect.Height)))
            .ToList();
        double pageHeight = page.Size.Height * PointsPerDip;
        return OcrPageLayout.Build(lines, pageHeight / bitmap.PixelHeight, pageHeight, bodySize);
    }

    private static T Wait<T>(IAsyncOperation<T> operation) => operation.AsTask().GetAwaiter().GetResult();

    private static void Wait(IAsyncAction action) => action.AsTask().GetAwaiter().GetResult();
}
