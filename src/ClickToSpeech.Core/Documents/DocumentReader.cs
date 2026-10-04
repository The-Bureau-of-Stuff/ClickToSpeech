namespace ClickToSpeech.Core.Documents;

public static class DocumentReader
{
    // M1 reads .txt and .docx; .md and .pdf follow (spec §4.2, §6 M2).
    public static IReadOnlyList<DocumentBlock> ReadBlocks(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".txt" => PlainTextReader.ReadBlocks(path),
            ".docx" => DocxReader.ReadBlocks(path),
            _ => throw new NotSupportedException($"'{Path.GetFileName(path)}' is not a supported document type."),
        };
}
