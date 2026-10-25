using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;

namespace ClickToSpeech.Core.Documents;

// One printed line, its words already joined with single spaces. Coordinates are PDF points, y upwards.
public sealed record PdfLine(string Text, double Left, double Right, double FontSize);

// A block of lines the layout analysis grouped together: a paragraph, several paragraphs, a heading,
// a running header or a column's worth of text. Lines are in reading order.
// Bottom and Top place it in the page margin or not; the lines carry their own horizontal extent.
public sealed record PdfTextBlock(double Bottom, double Top, IReadOnlyList<PdfLine> Lines)
{
    public double FontSize => PdfLayoutReader.Median(Lines.Select(line => line.FontSize));
}

public sealed record PdfPageBlocks(double Height, IReadOnlyList<PdfTextBlock> Blocks);

// Turns one page's positioned letters into blocks of lines in reading order.
//
// Typeset text goes through Docstrum, which finds the blocks and the reading order between them,
// so two columns read one after the other whatever order the file wrote them in. A scan's OCR
// layer does not: its words are sized and placed by their scanned boxes, and Docstrum splits such
// jittered text into blocks by size. The OCR engine has already put the text in reading order, so
// for an OCR layer the content order is trusted and blocks split where the text jumps.
//
// Within a block, lines are rebuilt from the words in content order either way. Docstrum's own
// lines split a slightly skewed line into several, out of order.
public static class PdfLayoutReader
{
    // A word this much smaller than its block is a subscript, a superscript or a footnote marker.
    private const double SmallWordRatio = 0.8;

    // How far above the previous word's baseline, in ems, a small word must sit to be a superscript.
    private const double SuperscriptRiseEms = 0.2;

    // Baselines this close, in ems, are the same printed line.
    private const double SameBaselineEms = 0.3;

    // A small word this close to the previous word, in ems, belongs to it: the 2 of CO2. Further
    // away it is a word of its own in a smaller font, such as small capitals.
    private const double TightGapEms = 0.15;

    // A baseline this far from the previous word's, as a fraction of the font size, starts a new
    // line even when the word is further right: a hanging indent, or after a stray mark an OCR
    // layer placed in the margin. A superscript rises only about half this far.
    private const double NewLineShiftRatio = 0.7;

    // In an OCR layer, a gap between lines this many times the page's usual line spacing separates
    // blocks.
    private const double BlockGapRatio = 1.4;

    // An OCR'd word this many times the page's usual word height is a speck, not text.
    private const double TallSpeckRatio = 4;

    public static PdfPageBlocks ReadPage(Page page)
    {
        // GetWords sorts by baseline, which scrambles a skewed OCR line; Letters is in content order.
        var letterOrder = new Dictionary<Letter, int>(ReferenceEqualityComparer.Instance);
        for (int index = 0; index < page.Letters.Count; index++)
        {
            letterOrder[page.Letters[index]] = index;
        }

        // Rotated text is a margin label or a chart axis, never the running text.
        List<Word> words = page.GetWords()
            .Where(word => word.TextOrientation == TextOrientation.Horizontal && !string.IsNullOrWhiteSpace(word.Text))
            .ToList();
        List<Word> InContentOrder(IEnumerable<Word> unordered) =>
            unordered.OrderBy(word => letterOrder[word.Letters[0]]).ToList();

        IEnumerable<IReadOnlyList<Word>> blocks;
        if (words.Count == 0)
        {
            blocks = [];
        }
        else if (words.All(IsInvisible))
        {
            blocks = SplitAtJumps(WithoutTallSpecks(InContentOrder(words)));
        }
        else
        {
            // Docstrum is given the words in GetWords' order. Its reading order breaks ties by input
            // order, and given content order it put a report's list of authors before its heading.
            blocks = UnsupervisedReadingOrderDetector.Instance.Get(DocstrumBoundingBoxes.Instance.GetBlocks(words))
                .Select(block => InContentOrder(block.TextLines.SelectMany(line => line.Words)));
        }

        var pageBlocks = new List<PdfTextBlock>();
        foreach (IReadOnlyList<Word> block in blocks)
        {
            IReadOnlyList<PdfLine> lines = BuildLines(block);
            if (lines.Count > 0)
            {
                pageBlocks.Add(new PdfTextBlock(
                    block.Min(word => word.BoundingBox.Bottom),
                    block.Max(word => word.BoundingBox.Top),
                    lines));
            }
        }

        return new PdfPageBlocks(page.Height, pageBlocks);
    }

    // A scan's rules, page edges and gutter shadows come out of OCR as "I" or "l" many lines tall.
    // Read, they are noise; kept, they stretch a header's block down out of the page margin.
    private static List<Word> WithoutTallSpecks(IReadOnlyList<Word> words)
    {
        double typicalHeight = Median(words.Select(word => word.BoundingBox.Height));
        return words.Where(word => word.BoundingBox.Height <= typicalHeight * TallSpeckRatio).ToList();
    }

    // A new block starts where the text climbs back up the page (the next column), or drops by
    // clearly more than the page's usual line spacing (below a header, above a footer, around a
    // heading). Measured against the page's own spacing, because a running header can sit only a
    // few points further from the text than one line does from the next.
    private static List<IReadOnlyList<Word>> SplitAtJumps(IReadOnlyList<Word> words) =>
        SplitAtJumps(GroupIntoLines(words), line => Median(line.Select(word => word.BoundingBox.Bottom)))
            .Select(block => (IReadOnlyList<Word>)block.SelectMany(line => line).ToList())
            .ToList();

    // Lines in reading order, by their baselines in PDF points (y upwards). Also splits a page this
    // app OCR'd itself (OcrPageLayout).
    internal static List<List<T>> SplitAtJumps<T>(IReadOnlyList<T> lines, Func<T, double> baseline)
    {
        double[] baselines = lines.Select(baseline).ToArray();
        // The lower middle of the drops: gaps only ever add large ones, and on a short page (a header
        // and two lines) the upper middle is the header's gap itself.
        double[] drops = baselines.Zip(baselines.Skip(1), (above, below) => above - below)
            .Where(drop => drop > 0)
            .Order()
            .ToArray();
        double lineSpacing = drops.Length == 0 ? 0 : drops[(drops.Length - 1) / 2];

        var blocks = new List<List<T>>();
        var current = new List<T>();
        for (int index = 0; index < lines.Count; index++)
        {
            double drop = index == 0 ? lineSpacing : baselines[index - 1] - baselines[index];
            if (current.Count > 0 && (drop < 0 || drop > lineSpacing * BlockGapRatio))
            {
                blocks.Add(current);
                current = [];
            }

            current.Add(lines[index]);
        }

        blocks.Add(current);
        return blocks;
    }

    // The upper of the middle two for an even count.
    internal static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.Order().ToArray();
        return sorted.Length == 0 ? 0 : sorted[sorted.Length / 2];
    }

    // Lines are built from the block's full-size words alone, in content order. Small words are
    // placed afterwards by position, because a typesetter may write a line's subscripts and
    // superscripts after the whole line ("GtCO ... 2 2"). A small word sitting tight against the
    // word before it is glued on (CO2, 21st); a raised one that is not an ordinal is a footnote
    // marker, a stray number read aloud mid-sentence, and is dropped.
    //
    // A scan's OCR layer is drawn invisible and sized to each word's scanned box, so its sizes are
    // noise, not typography, and its words are never small: placed by position they wander onto a
    // neighbouring line of the skewed scan.
    private static IReadOnlyList<PdfLine> BuildLines(IReadOnlyList<Word> words)
    {
        double blockSize = Median(words.Select(FontSize));
        bool IsFullSize(Word word) => IsInvisible(word) || FontSize(word) >= blockSize * SmallWordRatio;

        List<List<Word>> lines = GroupIntoLines(words.Where(IsFullSize));
        var attached = new Dictionary<Word, string>(ReferenceEqualityComparer.Instance);
        foreach (Word small in words.Where(word => !IsFullSize(word)))
        {
            Word? anchor = WordBefore(lines, small);
            if (anchor is null || IsFootnoteMarker(anchor, small))
            {
                continue;
            }

            bool tight = IsOrdinalSuffix(anchor, small) ||
                small.BoundingBox.Left - anchor.BoundingBox.Right < FontSize(anchor) * TightGapEms;
            attached[anchor] = attached.GetValueOrDefault(anchor, "") + (tight ? "" : " ") + small.Text;
        }

        return lines
            .Select(line => new PdfLine(
                string.Join(' ', line.Select(word => word.Text + attached.GetValueOrDefault(word, ""))),
                line.Min(word => word.BoundingBox.Left),
                line.Max(word => word.BoundingBox.Right),
                Median(line.Select(FontSize))))
            .ToList();
    }

    // An OCR layer sometimes writes a line's words out of order ("SKETCH HISTORICAL"), which
    // reads as a jump back to a new line. A fragment on the same baseline as the line before it is
    // part of that line, so it is merged back and the words put in left-to-right order.
    private static List<List<Word>> GroupIntoLines(IEnumerable<Word> words)
    {
        var lines = new List<List<Word>>();
        foreach (Word word in words)
        {
            if (lines.Count == 0 || StartsNewLine(lines[^1][^1], word))
            {
                lines.Add([]);
            }

            lines[^1].Add(word);
            if (lines.Count > 1 && SharesBaseline(lines[^2], lines[^1]))
            {
                lines[^2].AddRange(lines[^1]);
                lines[^2].Sort((left, right) => left.BoundingBox.Left.CompareTo(right.BoundingBox.Left));
                lines.RemoveAt(lines.Count - 1);
            }
        }

        return lines;
    }

    private static bool SharesBaseline(List<Word> line, List<Word> fragment)
    {
        double size = Median(line.Select(FontSize));
        return Math.Abs(Median(line.Select(word => word.BoundingBox.Bottom)) -
            Median(fragment.Select(word => word.BoundingBox.Bottom))) < size * SameBaselineEms;
    }

    private static bool StartsNewLine(Word previous, Word next)
    {
        double size = Math.Max(FontSize(previous), FontSize(next));
        return next.BoundingBox.Left < previous.BoundingBox.Left ||
            Math.Abs(previous.BoundingBox.Bottom - next.BoundingBox.Bottom) > size * NewLineShiftRatio;
    }

    // The last word to the left of a small word on the line it sits on, or null if it opens its
    // line or sits on none (a footnote marker at the margin, a stray mark between lines).
    private static Word? WordBefore(IEnumerable<List<Word>> lines, Word small)
    {
        double middle = (small.BoundingBox.Bottom + small.BoundingBox.Top) / 2;
        List<Word>? line = lines
            .Where(line =>
                middle >= line.Min(word => word.BoundingBox.Bottom) - FontSize(line[0]) / 2 &&
                middle <= line.Max(word => word.BoundingBox.Top) + FontSize(line[0]) / 2)
            .MinBy(line => Math.Abs(middle - line.Average(word => word.BoundingBox.Bottom)));
        return line?.LastOrDefault(word => word.BoundingBox.Left <= small.BoundingBox.Left);
    }

    private static bool IsFootnoteMarker(Word anchor, Word small) =>
        small.BoundingBox.Bottom > anchor.BoundingBox.Bottom + FontSize(anchor) * SuperscriptRiseEms &&
        !IsOrdinalSuffix(anchor, small);

    private static bool IsOrdinalSuffix(Word anchor, Word small) =>
        char.IsDigit(anchor.Text[^1]) && small.Text.ToLowerInvariant() is "st" or "nd" or "rd" or "th";

    private static bool IsInvisible(Word word) =>
        word.Letters.All(letter => letter.RenderingMode is TextRenderingMode.Neither or TextRenderingMode.NeitherClip);

    private static double FontSize(Word word) => Median(word.Letters.Select(letter => letter.PointSize));
}
