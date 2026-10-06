namespace ClickToSpeech.Core.Documents;

public static class DocumentReader
{
    // .md follows (spec §4.2).
    public static IReadOnlyList<DocumentBlock> ReadBlocks(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".txt" => PlainTextReader.ReadBlocks(path),
            ".docx" => DocxReader.ReadBlocks(path),
            ".pdf" => PdfReader.ReadBlocks(path),
            _ => throw new NotSupportedException($"'{Path.GetFileName(path)}' is not a supported document type."),
        };
}
