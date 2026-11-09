using System.Runtime.InteropServices;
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

    // A page read upright with this small a share of real words (RealWordShare) is read again at the
    // other quarter turns, and a turned reading kept only if it reaches this share itself. Measured on
    // a scanned letter: upright, 193 of 301 words were real; turned a quarter either way, 0 of 40.
    // Requiring the turned reading to pass, not merely to beat the upright one, keeps a correct page
    // of short words (Chinese or Japanese, read a character at a time) from losing to turned junk;
    // such a page still costs the three extra readings. Upside down the letter read as letter-runs
    // ("SJÖUO!UPDJd buppng", 108 of 229), so an upside-down page is not caught by this.
    private const double MinRealWordShare = 0.25;

    private static readonly BitmapRotation[] OtherTurns =
        [BitmapRotation.Clockwise90Degrees, BitmapRotation.Clockwise270Degrees, BitmapRotation.Clockwise180Degrees];

    private const double PointsPerDip = 72.0 / 96.0;

    public static bool IsAvailable => OcrEngine.TryCreateFromUserProfileLanguages() is not null;

    // What LoadFromFileAsync fails with on a protected PDF, measured on 2026-11-09. Wrong or no password,
    // on RC4 and AES-128. AES-256 fails with the second whatever the password, right ones included.
    private const int WrongPasswordResult = unchecked((int)0x8007052B);
    private const int UnsupportedEncryptionResult = unchecked((int)0x80048040);

    // The PDF is opened before the engine is looked for, so a language with no recognition doesn't
    // send the user off to install one for a PDF Windows could never have opened.
    public static ScannedPageReader? TryOpen(string path, string? password)
    {
        WindowsPdfDocument document = Load(path, password);
        OcrEngine? engine = OcrEngine.TryCreateFromUserProfileLanguages();
        return engine is null ? null : new ScannedPageReader(document, engine);
    }

    private static WindowsPdfDocument Load(string path, string? password)
    {
        StorageFile file = Wait(StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)));
        try
        {
            return Wait(password is null
                ? WindowsPdfDocument.LoadFromFileAsync(file)
                : WindowsPdfDocument.LoadFromFileAsync(file, password));
        }
        catch (COMException exception) when (exception.HResult == WrongPasswordResult)
        {
            throw new PdfPasswordException(Path.GetFileName(path), exception);
        }
        catch (COMException exception) when (exception.HResult == UnsupportedEncryptionResult)
        {
            throw new PdfEncryptionNotSupportedException(Path.GetFileName(path), exception);
        }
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
        if (RealWordShare(result) is double uprightShare && uprightShare < MinRealWordShare)
        {
            double bestShare = uprightShare;
            foreach (BitmapRotation otherTurn in OtherTurns)
            {
                OcrResult turned = Recognize(decoder, width, height, otherTurn);
                if (RealWordShare(turned) is double turnedShare && turnedShare >= MinRealWordShare &&
                    turnedShare > bestShare)
                {
                    result = turned;
                    turn = otherTurn;
                    bestShare = turnedShare;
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

    // Of a reading's words with a letter in them, the share that are three letters or more and
    // nothing else. Words of figures and symbols are left out, so a statement's columns of amounts
    // are not taken for junk. Null when no word has a letter.
    private static double? RealWordShare(OcrResult result)
    {
        List<string> lettered = result.Lines
            .SelectMany(line => line.Words)
            .Select(word => word.Text)
            .Where(text => text.Any(char.IsLetter))
            .ToList();
        return lettered.Count == 0
            ? null
            : lettered.Count(text => text.Length >= 3 && text.All(char.IsLetter)) / (double)lettered.Count;
    }

    private static T Wait<T>(IAsyncOperation<T> operation) => operation.AsTask().GetAwaiter().GetResult();

    private static void Wait(IAsyncAction action) => action.AsTask().GetAwaiter().GetResult();
}
