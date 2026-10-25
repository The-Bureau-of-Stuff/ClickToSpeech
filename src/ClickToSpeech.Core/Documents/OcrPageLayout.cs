namespace ClickToSpeech.Core.Documents;

// One line as Windows OCR returned it, in the rendered page's pixels, y downwards.
public sealed record OcrTextLine(string Text, double Left, double Top, double Right, double Bottom)
{
    public double Height => Bottom - Top;
}

// Turns the lines Windows OCR found on one page into the blocks PdfParagraphs reads, so a page this
// app recognised itself gets the same headings, paragraphs, de-hyphenation and running-text removal
// as a page with a text layer.
//
// The engine's line order is kept: it reads a column, or a letterhead's right-hand block, as a
// region of its own, which is the reading order a page's layout calls for. Blocks split where the
// text climbs back up or drops by more than the page's line spacing, as for an OCR layer.
//
// Sizes are not what typeset text gives. A line's box is tight around its ink, so a line of short
// lowercase letters ("contract.") measured 33 px where a full line measured 55, and would be dropped
// as small print. And pages differ: a letter's price table scanned at 9.6 pt beside 13 pt pages and
// was dropped whole. So each line is sized against its own page's usual line height, never below
// it, and that height is given the document's body size: a large line can still read as a
// heading, but no line is ever dropped for being small.
public static class OcrPageLayout
{
    // Fragments of one printed line are at most this far apart, in line heights: a list number sat
    // 1.2 heights from its item, words 0.4 apart. A column's gutter is wider.
    private const double FragmentGapHeights = 1.5;

    // Two lines whose middles are within this fraction of a line height are on the same line.
    private const double SameLineHeights = 0.5;

    // bodySize is the font size of the document's text-layer pages, so a scanned page among them
    // reads as body text, not as headings or small print.
    public static PdfPageBlocks Build(
        IReadOnlyList<OcrTextLine> lines, double pointsPerPixel, double pageHeight, double bodySize)
    {
        List<OcrTextLine> joined = WithFragmentsJoined(lines);
        if (joined.Count == 0)
        {
            return new PdfPageBlocks(pageHeight, []);
        }

        double usualHeight = PdfLayoutReader.Median(joined.Select(line => line.Height));
        double FromTop(double pixels) => pageHeight - pixels * pointsPerPixel;
        PdfLine ToPdfLine(OcrTextLine line) =>
            new(line.Text, line.Left * pointsPerPixel, line.Right * pointsPerPixel,
                Math.Max(line.Height, usualHeight) / usualHeight * bodySize);

        List<PdfTextBlock> blocks = PdfLayoutReader.SplitAtJumps(joined, line => FromTop(line.Bottom))
            .Select(block => new PdfTextBlock(
                FromTop(block.Max(line => line.Bottom)),
                FromTop(block.Min(line => line.Top)),
                block.Select(ToPdfLine).ToList()))
            .ToList();
        return new PdfPageBlocks(pageHeight, blocks);
    }

    // The engine returns some printed lines in pieces, at word gaps, and not always left to right
    // ("Page 2," "line 4:" "the committee..."); and it reads a numbered list's numbers as a column of
    // their own, all before the items ("1." "2." "3." then "Final Specification"). Left apart, a piece
    // a few pixels higher than the one before reads as the text climbing back up, and starts a block.
    // So pieces on one line, close together, are joined left to right, and the whole line goes where
    // its widest piece was: a list number then lands with its own item, not with the other numbers.
    private static List<OcrTextLine> WithFragmentsJoined(IReadOnlyList<OcrTextLine> lines)
    {
        var result = new List<OcrTextLine>();
        foreach (OcrTextLine line in lines)
        {
            int partner = result.FindIndex(other => AreFragmentsOfOneLine(other, line));
            if (partner < 0)
            {
                result.Add(line);
                continue;
            }

            OcrTextLine other = result[partner];
            (OcrTextLine left, OcrTextLine right) = other.Left < line.Left ? (other, line) : (line, other);
            var joined = new OcrTextLine(
                $"{left.Text} {right.Text}",
                left.Left,
                Math.Min(left.Top, right.Top),
                Math.Max(left.Right, right.Right),
                Math.Max(left.Bottom, right.Bottom));
            if (line.Right - line.Left > other.Right - other.Left)
            {
                result.RemoveAt(partner);
                result.Add(joined);
            }
            else
            {
                result[partner] = joined;
            }
        }

        return result;
    }

    // Measured by the shorter of the two: pieces of one printed line are much the same height, and a
    // letterhead's logo, three lines tall, would otherwise reach across to the address beside it.
    private static bool AreFragmentsOfOneLine(OcrTextLine first, OcrTextLine second)
    {
        double height = Math.Min(first.Height, second.Height);
        double gap = Math.Max(first.Left, second.Left) - Math.Min(first.Right, second.Right);
        return Math.Abs((first.Top + first.Bottom) / 2 - (second.Top + second.Bottom) / 2) < height * SameLineHeights &&
            gap >= 0 && gap <= height * FragmentGapHeights;
    }
}
