using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace ClickToSpeech.Core.Documents;

// Reported after each scanned page is read by OCR, which takes about half a second a page where a
// text layer takes milliseconds, so a long scan needs visible progress. It counts the pages being
// recognised, not the document's: a report with one scanned page among fifty is one of one.
public sealed record RecognitionProgress(int PagesRead, int PagesToRead);

public static class PdfReader
{
    // Whether a page with no text can be read at all: Windows needs a language with recognition
    // installed. Without one, a scan still yields no text.
    public static bool CanRecognizeText => ScannedPageReader.IsAvailable;

    // A scanned page with no text layer around it is sized as this.
    private const double DefaultBodySize = 12;

    // A page with no text of its own, a scan or text drawn as shapes, is read by OCR, page by page,
    // so a typeset report with one scanned page (a signed form, say) is read whole. The text pages
    // are read first, for the body size the scanned ones are measured against. RecognitionProgress
    // counts the scanned pages alone. Cancellation is checked before each scanned page, the only
    // part long enough to need it: a 568-page scan takes minutes.
    public static IReadOnlyList<DocumentBlock> ReadBlocks(
        string path,
        IProgress<RecognitionProgress>? recognition = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using PdfDocument document = PdfDocument.Open(path);
            List<PdfPageBlocks> pages = document.GetPages().Select(PdfLayoutReader.ReadPage).ToList();
            List<int> textless = Enumerable.Range(0, pages.Count)
                .Where(index => pages[index].Blocks.Count == 0)
                .ToList();
            if (textless.Count > 0 && ScannedPageReader.TryOpen(path) is ScannedPageReader scanned)
            {
                List<PdfTextBlock> typeset = pages.SelectMany(page => page.Blocks).ToList();
                double bodySize = typeset.Count > 0 ? PdfParagraphs.BodyFontSize(typeset) : DefaultBodySize;
                for (int done = 0; done < textless.Count; done++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    pages[textless[done]] = scanned.ReadPage(textless[done], bodySize);
                    recognition?.Report(new RecognitionProgress(done + 1, textless.Count));
                }
            }

            return PdfParagraphs.Build(RunningTextFilter.RemoveFrom(pages));
        }
        catch (PdfDocumentEncryptedException exception)
        {
            throw new InvalidDataException($"'{Path.GetFileName(path)}' is password-protected.", exception);
        }
    }
}
