using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig.Core;

namespace ClickToSpeech.Core.Documents;

public static class DocumentReader
{
    // .md follows (spec §4.2); the shell extension's list already has it.
    public static readonly IReadOnlyList<string> SupportedExtensions = [".txt", ".docx", ".pdf"];

    // recognition reports each PDF page read by OCR, and cancellation stops between them; nothing
    // else takes long enough to need either.
    public static IReadOnlyList<DocumentBlock> ReadBlocks(
        string path,
        IProgress<RecognitionProgress>? recognition = null,
        CancellationToken cancellationToken = default) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".txt" => PlainTextReader.ReadBlocks(path),
            ".docx" => DocxReader.ReadBlocks(path),
            ".pdf" => PdfReader.ReadBlocks(path, recognition, cancellationToken),
            _ => throw new NotSupportedException($"'{Path.GetFileName(path)}' is not a supported document type."),
        };

    // What ReadBlocks throws for a document it can't read, as opposed to a bug: the file is gone,
    // locked or unreadable, damaged, or not what its extension says.
    public static bool IsUnreadableDocument(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException
            or FileFormatException or OpenXmlPackageException or PdfDocumentFormatException;
}
