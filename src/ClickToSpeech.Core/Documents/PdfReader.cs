using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace ClickToSpeech.Core.Documents;

// A scanned PDF with no text layer yields no blocks, which the caller reports as a document with
// nothing to read; it is never OCR'd here.
public static class PdfReader
{
    public static IReadOnlyList<DocumentBlock> ReadBlocks(string path)
    {
        try
        {
            using PdfDocument document = PdfDocument.Open(path);
            List<PdfPageBlocks> pages = document.GetPages().Select(PdfLayoutReader.ReadPage).ToList();
            return PdfParagraphs.Build(RunningTextFilter.RemoveFrom(pages));
        }
        catch (PdfDocumentEncryptedException exception)
        {
            throw new InvalidDataException($"'{Path.GetFileName(path)}' is password-protected.", exception);
        }
    }
}
