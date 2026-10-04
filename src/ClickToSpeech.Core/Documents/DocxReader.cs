using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace ClickToSpeech.Core.Documents;

// Reads the main body's paragraphs in document order. Tables and text boxes are skipped for now:
// read cell by cell they come out as a string of unrelated fragments, and a text box's paragraphs
// appear twice in the file (the modern drawing and its VML fallback). Headers, footers, footnotes
// and comments live in other parts and are never reached.
public static class DocxReader
{
    private const int MaxStyleChainDepth = 16;

    public static IReadOnlyList<DocumentBlock> ReadBlocks(string path)
    {
        using WordprocessingDocument document = WordprocessingDocument.Open(path, isEditable: false);
        MainDocumentPart main = document.MainDocumentPart
            ?? throw new InvalidDataException($"'{Path.GetFileName(path)}' is not a Word document.");
        Body? body = main.Document?.Body;
        if (body is null)
        {
            return [];
        }

        Dictionary<string, Style> stylesById = main.StyleDefinitionsPart?.Styles?
            .Elements<Style>()
            .Where(style => style.StyleId?.Value is not null)
            .GroupBy(style => style.StyleId!.Value!)
            .ToDictionary(group => group.Key, group => group.First())
            ?? [];

        var blocks = new List<DocumentBlock>();
        foreach (Paragraph paragraph in body.Descendants<Paragraph>())
        {
            if (paragraph.Ancestors<Table>().Any() || paragraph.Ancestors<TextBoxContent>().Any())
            {
                continue;
            }

            string text = PlainTextReader.CollapseWhitespace(ParagraphText(paragraph));
            if (text.Length == 0)
            {
                continue;
            }

            BlockKind kind = IsHeading(paragraph, stylesById) ? BlockKind.Heading : BlockKind.Paragraph;
            blocks.Add(new DocumentBlock(kind, text));
        }

        return blocks;
    }

    // w:t only, so tracked deletions (w:delText) and field codes (w:instrText) are never read, and
    // only the runs that belong to this paragraph rather than to a text box nested inside it.
    private static string ParagraphText(Paragraph paragraph)
    {
        var text = new StringBuilder();
        foreach (OpenXmlElement element in paragraph.Descendants())
        {
            if (element.Ancestors<Paragraph>().First() != paragraph)
            {
                continue;
            }

            switch (element)
            {
                case Text run:
                    text.Append(run.Text);
                    break;
                case TabChar or Break or CarriageReturn:
                    text.Append(' ');
                    break;
                case NoBreakHyphen:
                    text.Append('-');
                    break;
            }
        }

        return text.ToString();
    }

    // Word's built-in headings are matched by style *name*: the style id is translated in
    // non-English Word ("berschrift1"), the name stays "heading 1". An outline level, set on the
    // paragraph or anywhere up its style's basedOn chain, also marks a heading.
    private static bool IsHeading(Paragraph paragraph, IReadOnlyDictionary<string, Style> stylesById)
    {
        if (paragraph.ParagraphProperties?.OutlineLevel?.Val?.Value is < 9)
        {
            return true;
        }

        string? styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
        for (int depth = 0; styleId is not null && depth < MaxStyleChainDepth; depth++)
        {
            if (!stylesById.TryGetValue(styleId, out Style? style))
            {
                return false;
            }

            string name = style.StyleName?.Val?.Value ?? "";
            if (name.StartsWith("heading ", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Title", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Subtitle", StringComparison.OrdinalIgnoreCase) ||
                style.StyleParagraphProperties?.OutlineLevel?.Val?.Value is < 9)
            {
                return true;
            }

            styleId = style.BasedOn?.Val?.Value;
        }

        return false;
    }
}
