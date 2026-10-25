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
// page rotated in the file is read upright, and a scan lying on its side is turned (ReadPage). The
// engine reads the languages of the user's profile that have recognition installed; with none,
// there is no reader and the page stays empty.
//
// DocumentReader is synchronous and always runs off the UI thread, so each WinRT call is waited on.
internal sealed class ScannedPageReader(WindowsPdfDocument document, OcrEngine engine)
{
    // Pages are rendered for 300 dpi, then scaled to exactly that, so the engine reads the same image
    // whatever the display scaling. The render alone is enlarged by it: an A4 page asked for at
    // 1985 px came back 2778 px wide on this machine.
    private const double RecognitionDpi = 300;

    private const double DipsPerInch = 96;

    // A page read upright with words but this small a share of real ones (three letters or more) is
    // read again at the other quarter turns, and the reading with the most real words kept. Measured
    // on a scanned letter: upright, 193 of 301 words; turned a quarter either way, 0 of 40. Upside
    // down it read as letters ("SJÖUO!UPDJd buppng", 108 of 229), so an upside-down page is not
    // caught by this.
    private const double RealWordShare = 0.25;

    private static readonly BitmapRotation[] OtherTurns =
        [BitmapRotation.Clockwise90Degrees, BitmapRotation.Clockwise270Degrees, BitmapRotation.Clockwise180Degrees];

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
        double scale = RecognitionDpi / DipsPerInch;
        double fit = Math.Min(1, OcrEngine.MaxImageDimension / (Math.Max(page.Size.Width, page.Size.Height) * scale));
        uint width = (uint)(page.Size.Width * scale * fit);
        uint height = (uint)(page.Size.Height * scale * fit);

        using var rendered = new InMemoryRandomAccessStream();
        Wait(page.RenderToStreamAsync(
            rendered, new WindowsPdfRenderOptions { DestinationWidth = width, DestinationHeight = height }));
        BitmapDecoder decoder = Wait(BitmapDecoder.CreateAsync(rendered));

        BitmapRotation turn = BitmapRotation.None;
        OcrResult result = Recognize(decoder, width, height, turn);
        List<OcrWord> words = result.Lines.SelectMany(line => line.Words).ToList();
        if (words.Count > 0 && RealWordCount(result) < words.Count * RealWordShare)
        {
            foreach (BitmapRotation otherTurn in OtherTurns)
            {
                OcrResult turned = Recognize(decoder, width, height, otherTurn);
                if (RealWordCount(turned) > RealWordCount(result))
                {
                    result = turned;
                    turn = otherTurn;
                }
            }
        }

        List<OcrTextLine> lines = result.Lines
            .Where(line => line.Words.Count > 0)
            .Select(line => new OcrTextLine(
                line.Text,
                line.Words.Min(word => word.BoundingRect.X),
                line.Words.Min(word => word.BoundingRect.Y),
                line.Words.Max(word => word.BoundingRect.X + word.BoundingRect.Width),
                line.Words.Max(word => word.BoundingRect.Y + word.BoundingRect.Height)))
            .ToList();

        // A quarter turn swaps the page's sides; positions are then in the turned page's space.
        bool quarterTurn = turn is BitmapRotation.Clockwise90Degrees or BitmapRotation.Clockwise270Degrees;
        double pointsPerPixel = page.Size.Width * PointsPerDip / width;
        double pageHeight = (quarterTurn ? width : height) * pointsPerPixel;
        return OcrPageLayout.Build(lines, pointsPerPixel, pageHeight, bodySize);
    }

    private OcrResult Recognize(BitmapDecoder decoder, uint width, uint height, BitmapRotation turn)
    {
        var transform = new BitmapTransform { ScaledWidth = width, ScaledHeight = height, Rotation = turn };
        using SoftwareBitmap bitmap = Wait(decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage));
        return Wait(engine.RecognizeAsync(bitmap));
    }

    private static int RealWordCount(OcrResult result) =>
        result.Lines
            .SelectMany(line => line.Words)
            .Count(word => word.Text.Length >= 3 && word.Text.All(char.IsLetter));

    private static T Wait<T>(IAsyncOperation<T> operation) => operation.AsTask().GetAwaiter().GetResult();

    private static void Wait(IAsyncAction action) => action.AsTask().GetAwaiter().GetResult();
}
