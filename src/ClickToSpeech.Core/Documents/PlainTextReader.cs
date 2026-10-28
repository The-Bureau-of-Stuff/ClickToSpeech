using System.Text;
using System.Text.RegularExpressions;

namespace ClickToSpeech.Core.Documents;

// Plain text has no headings, so every block is a paragraph.
public static partial class PlainTextReader
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static IReadOnlyList<DocumentBlock> ReadBlocks(string path) =>
        SplitParagraphs(Decode(File.ReadAllBytes(path)));

    // Spec §4.2's order: a BOM, then UTF-8, then the system codepage. A file that is valid UTF-8 is
    // almost never meant as anything else, while ANSI text with accents is almost never valid UTF-8.
    public static string Decode(byte[] bytes)
    {
        Encoding? bomEncoding = EncodingFromBom(bytes, out int bomLength);
        if (bomEncoding is not null)
        {
            return bomEncoding.GetString(bytes, bomLength, bytes.Length - bomLength);
        }

        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // Codepage 0 is the system's ANSI codepage once the provider is registered.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(0).GetString(bytes);
        }
    }

    // Paragraphs are separated by blank lines, and a hard-wrapped paragraph's lines are joined. A
    // file with no blank line at all is one paragraph per line instead: joining its lines would
    // read the whole document as one breathless paragraph.
    public static IReadOnlyList<DocumentBlock> SplitParagraphs(string text)
    {
        string normalised = NormaliseLineEndings(text);
        string[] chunks = BlankLines().IsMatch(normalised)
            ? BlankLines().Split(normalised)
            : normalised.Split('\n');

        return chunks
            .Select(CollapseWhitespace)
            .Where(chunk => chunk.Length > 0)
            .Select(chunk => new DocumentBlock(BlockKind.Paragraph, chunk))
            .ToList();
    }

    internal static string NormaliseLineEndings(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    internal static string CollapseWhitespace(string text) => Whitespace().Replace(text, " ").Trim();

    private static Encoding? EncodingFromBom(byte[] bytes, out int bomLength)
    {
        (Encoding? encoding, bomLength) = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => (Encoding.UTF8, 3),
            [0xFF, 0xFE, ..] => (Encoding.Unicode, 2),
            [0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2),
            _ => ((Encoding?)null, 0),
        };
        return encoding;
    }

    [GeneratedRegex(@"\n[ \t]*\n\s*")]
    private static partial Regex BlankLines();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
