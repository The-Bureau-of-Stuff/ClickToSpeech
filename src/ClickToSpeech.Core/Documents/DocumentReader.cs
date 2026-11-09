using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig.Core;

namespace ClickToSpeech.Core.Documents;

public static class DocumentReader
{
    public static readonly IReadOnlyList<string> SupportedExtensions = [".txt", ".md", ".docx", ".pdf"];

    // recognition reports each PDF page read by OCR, and cancellation stops between them; nothing
    // else takes long enough to need either. pdfPassword opens a protected PDF, after PdfPasswordException
    // has said one is needed.
    public static IReadOnlyList<DocumentBlock> ReadBlocks(
        string path,
        IProgress<RecognitionProgress>? recognition = null,
        CancellationToken cancellationToken = default,
        string? pdfPassword = null) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".txt" => PlainTextReader.ReadBlocks(path),
            ".md" => MarkdownReader.ReadBlocks(path),
            ".docx" => DocxReader.ReadBlocks(path),
            ".pdf" => PdfReader.ReadBlocks(path, recognition, cancellationToken, pdfPassword),
            _ => throw new NotSupportedException($"'{Path.GetFileName(path)}' is not a supported document type."),
        };

    // What ReadBlocks throws for a document it can't read, as opposed to a bug: the file is gone,
    // locked or unreadable, damaged, not what its extension says, or a PDF it can't open. The app
    // answers the last two kinds itself; the command line has no way to ask for a password.
    public static bool IsUnreadableDocument(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException
            or FileFormatException or OpenXmlPackageException or PdfDocumentFormatException
            or PdfPasswordException or PdfEncryptionNotSupportedException;
}
