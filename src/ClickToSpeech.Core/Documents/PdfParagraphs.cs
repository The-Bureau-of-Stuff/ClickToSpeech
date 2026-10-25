using System.Text;
using System.Text.RegularExpressions;

namespace ClickToSpeech.Core.Documents;

// Turns a PDF's blocks of printed lines into the headings and paragraphs a listener hears.
//
// Sizes are judged against the body text's font size, the one most of the document is set in.
// Text clearly smaller is a footnote, a chart label or a figure's tick marks; read aloud in the
// middle of the text it interrupts, so it is skipped, as are figure and table captions. Text
// clearly larger, and short, is a heading.
//
// This holds for a scan's OCR layer too. Its sizes are noise word by word, which is why the layout
// reader ignores them there, but a line's median still follows the printed type: on Internet
// Archive's Origin of Species this rule drops the footnotes and the index and no body line.
public static partial class PdfParagraphs
{
    private const double SmallTextRatio = 0.85;
    private const double HeadingRatio = 1.15;
    private const int MaxHeadingLines = 3;

    // A first line indented by this many ems starts a paragraph.
    private const double IndentEms = 0.8;

    // A line ending this far short of the block's right edge, as a fraction of its width, ends a
    // paragraph if it ends a sentence. Ragged-right text is never this short mid-paragraph.
    private const double ShortLineFraction = 0.2;

    // Shorter still, it ends one whenever the next line starts with a capital, even without a full
    // stop: a list of labels ("SPM: Summary for Policymakers" / "TS: Technical Summary").
    private const double ListLineFraction = 0.4;

    public static IReadOnlyList<DocumentBlock> Build(IReadOnlyList<PdfPageBlocks> pages)
    {
        List<PdfTextBlock> blocks = pages.SelectMany(page => page.Blocks).ToList();
        if (blocks.Count == 0)
        {
            return [];
        }

        double bodySize = BodyFontSize(blocks);
        var joiner = new LineJoiner(blocks.SelectMany(block => block.Lines).Select(line => line.Text));
        var output = new List<(BlockKind Kind, string Text, bool RunsOn)>();
        foreach (PdfTextBlock wholeBlock in blocks)
        {
            // Line by line, so a caption still reads as one after the chart labels above it go.
            PdfTextBlock block = wholeBlock with
            {
                Lines = wholeBlock.Lines.Where(line => line.FontSize >= bodySize * SmallTextRatio).ToList(),
            };
            if (block.Lines.Count == 0 || IsCaption(block) || IsNoise(block))
            {
                continue;
            }

            if (block.FontSize >= bodySize * HeadingRatio && block.Lines.Count <= MaxHeadingLines)
            {
                output.Add((BlockKind.Heading, JoinLines(block.Lines, joiner), false));
                continue;
            }

            List<IReadOnlyList<PdfLine>> paragraphs = SplitParagraphs(block).ToList();
            foreach (IReadOnlyList<PdfLine> paragraph in paragraphs)
            {
                string text = JoinLines(paragraph, joiner);
                bool runsOn = paragraph == paragraphs[^1] && block.Lines.Count > 1 &&
                    Shortfall(block, paragraph[^1]) < ShortLineFraction;
                // Only a block's first paragraph can carry on from before a break; a later one was split
                // from it on purpose, by a bullet, an indent or a short line.
                bool continues = output.Count > 0 && paragraph == paragraphs[0] &&
                    ContinuesPrevious(output[^1], text, paragraph.Count);
                if (continues)
                {
                    output[^1] = (BlockKind.Paragraph, joiner.Join(output[^1].Text, text), runsOn);
                }
                else
                {
                    output.Add((BlockKind.Paragraph, text, runsOn));
                }
            }
        }

        return output
            .Select(block => new DocumentBlock(block.Kind, Tidy(block.Text)))
            .Where(block => block.Text.Length > 0)
            .ToList();
    }

    // The size most of the document's characters are set in, to the nearest half point.
    internal static double BodyFontSize(IEnumerable<PdfTextBlock> blocks) =>
        blocks
            .SelectMany(block => block.Lines)
            .GroupBy(line => Math.Round(line.FontSize * 2) / 2)
            .MaxBy(group => group.Sum(line => line.Text.Length))!
            .Key;

    private static bool IsCaption(PdfTextBlock block) => Caption().IsMatch(block.Lines[0].Text);

    // Chart tick labels ("0 10 20"), and on a scan, specks and page edges OCR'd as "U" or "A—".
    // "A.1", a report's section label, is kept.
    private static bool IsNoise(PdfTextBlock block)
    {
        string text = string.Concat(block.Lines.Select(line => line.Text));
        return !text.Any(char.IsLetter) || text.Count(char.IsLetterOrDigit) < 2;
    }

    private static IEnumerable<IReadOnlyList<PdfLine>> SplitParagraphs(PdfTextBlock block)
    {
        double flushLeft = PdfLayoutReader.Median(block.Lines.Select(line => line.Left));
        var paragraph = new List<PdfLine>();
        foreach (PdfLine line in block.Lines)
        {
            if (paragraph.Count > 0 && StartsParagraph(block, paragraph[^1], line, flushLeft))
            {
                yield return paragraph;
                paragraph = [];
            }

            paragraph.Add(line);
        }

        yield return paragraph;
    }

    private static bool StartsParagraph(PdfTextBlock block, PdfLine previous, PdfLine line, double flushLeft)
    {
        if (LineJoiner.EndsWithHyphen(previous.Text))
        {
            return false;
        }

        double shortfall = Shortfall(block, previous);
        bool previousEnded = shortfall >= ShortLineFraction || SentenceEnd().IsMatch(previous.Text);

        // Only after a line that ended: on a scan, a speck before a word mid-sentence OCRs as a bullet.
        if (Bullet().IsMatch(line.Text) && previousEnded)
        {
            return true;
        }

        // Indented from the line above too: the lines beside a drop capital are all indented, each a
        // fraction of a point apart on a scan.
        double indent = line.FontSize * IndentEms;
        bool indented = line.Left > flushLeft + indent && line.Left > previous.Left + indent;
        return indented ||
            (shortfall >= ShortLineFraction && SentenceEnd().IsMatch(previous.Text)) ||
            (shortfall >= ListLineFraction && char.IsUpper(line.Text[0]));
    }

    // How far short of the block's right edge a line stops, as a fraction of the block's width.
    private static double Shortfall(PdfTextBlock block, PdfLine line)
    {
        double right = block.Lines.Max(blockLine => blockLine.Right);
        double width = right - block.Lines.Min(blockLine => blockLine.Left);
        return width <= 0 ? 0 : (right - line.Right) / width;
    }

    private static string JoinLines(IEnumerable<PdfLine> lines, LineJoiner joiner)
    {
        string text = "";
        foreach (PdfLine line in lines)
        {
            text = joiner.Join(text, Bullet().Replace(line.Text, ""));
        }

        return text;
    }

    // A paragraph cut by a column or page break stops mid-sentence. The next block picks it up in
    // lower case, or, when the cut came mid-line ("error on the" / "ImageNet test set"), the text
    // so far ran to the block's right edge; a paragraph that ended there would have ended short.
    // A lone capitalised line with no full stop is a label or a heading in body type, not the rest
    // of a sentence.
    private static bool ContinuesPrevious(
        (BlockKind Kind, string Text, bool RunsOn) previous, string text, int lineCount)
    {
        if (previous.Kind != BlockKind.Paragraph || SentenceEnd().IsMatch(previous.Text) || text.Length == 0)
        {
            return false;
        }

        return char.IsLower(text[0]) || (previous.RunsOn && (lineCount > 1 || SentenceEnd().IsMatch(text)));
    }

    // Typographic ligatures (U+FB00-FB06) come through as single characters some voices skip, and a
    // dropped superscript leaves its neighbour's space before a comma.
    private static string Tidy(string text)
    {
        var tidy = new StringBuilder(text.Length);
        foreach (char character in text)
        {
            tidy.Append((int)character is >= 0xFB00 and <= 0xFB06
                ? character.ToString().Normalize(NormalizationForm.FormKC)
                : character);
        }

        return SpaceBeforePunctuation().Replace(PlainTextReader.CollapseWhitespace(tidy.ToString()), "$1");
    }

    [GeneratedRegex(@"^(fig(ure)?\.?|table|chart)\s+[\w.-]*\d[\w.-]*\s*[.:|]", RegexOptions.IgnoreCase)]
    private static partial Regex Caption();

    [GeneratedRegex(@"^\s*[•▪◦●■‣*]\s+")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"[.!?…:;][""”’')\]]*\s*$")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\s+([,.;:!?)\]])")]
    private static partial Regex SpaceBeforePunctuation();
}
