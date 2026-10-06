using System.Text.RegularExpressions;

namespace ClickToSpeech.Core.Documents;

// Removes running headers, running footers and page numbers: the text a reader's eye skips but a
// voice would read aloud every page (spec §4.2). Only blocks wholly inside the page's top or bottom
// margin are candidates, so a repeated phrase in the body ("See Figure 2") is never taken for one.
//
// A margin block is running text when it:
// - is a page number on its own ("12", "Page 3 of 40", "- iv -");
// - starts or ends with that page's printed number ("83 NATURE OF THE CHECKS"), however rarely
//   its words appear;
// - shares its line with a page-number block, as a book's header does when OCR splits it;
// - repeats on another page, numbers and word order aside ("12 HISTORICAL SKETCH").
//
// Any number in a margin line is not enough: "2. Related Work" or "Chapter 4" at the top of a
// column is a heading. Only the page's own number marks a header.
public static partial class RunningTextFilter
{
    private const double MarginFraction = 0.12;

    // A book's running headers alternate (title on the left page, chapter on the right) and change
    // with each section, so a short section's header appears on only two pages.
    private const int MinRepeats = 2;

    // Printed page numbers run at a fixed offset from the PDF's page order. An offset seen on this
    // many pages is the document's numbering; a heading's number matches it only by coincidence.
    private const int MinOffsetPages = 3;

    public static IReadOnlyList<PdfPageBlocks> RemoveFrom(IReadOnlyList<PdfPageBlocks> pages)
    {
        Dictionary<string, int> pagesWithMarginText = pages
            .SelectMany(page => page.Blocks.Where(block => IsInMargin(block, page.Height)).Select(Signature).Distinct())
            .GroupBy(signature => signature)
            .ToDictionary(group => group.Key, group => group.Count());

        // A label such as "A.2.4" has no words left to compare, and is not a header for sharing
        // that with every page number.
        bool IsRepeated(string signature) => signature.Length > 0 && pagesWithMarginText[signature] >= MinRepeats;

        // A front matter numbered separately from the body has an offset of its own, so every
        // offset common enough counts, not only the most common one.
        HashSet<int> pageNumberOffsets = pages
            .SelectMany((page, index) => page.Blocks
                .Where(block => IsInMargin(block, page.Height) && block.Lines.Count == 1)
                .SelectMany(block => EdgeNumbers(block.Lines[0].Text))
                .Select(number => number - index)
                .Distinct())
            .GroupBy(offset => offset)
            .Where(group => group.Count() >= MinOffsetPages)
            .Select(group => group.Key)
            .ToHashSet();

        return pages
            .Select((page, index) =>
            {
                List<PdfTextBlock> pageNumbers = page.Blocks
                    .Where(block => IsInMargin(block, page.Height) && IsPageNumber(block))
                    .ToList();
                bool CarriesPageNumber(PdfTextBlock block) =>
                    block.Lines.Count == 1 &&
                    EdgeNumbers(block.Lines[0].Text).Any(number => pageNumberOffsets.Contains(number - index));
                bool IsRunningText(PdfTextBlock block) =>
                    IsInMargin(block, page.Height) &&
                    (pageNumbers.Contains(block) ||
                        CarriesPageNumber(block) ||
                        pageNumbers.Any(number => SharesLine(block, number)) ||
                        IsRepeated(Signature(block)));

                return page with { Blocks = page.Blocks.Where(block => !IsRunningText(block)).ToList() };
            })
            .ToList();
    }

    private static bool IsInMargin(PdfTextBlock block, double pageHeight) =>
        block.Bottom >= pageHeight * (1 - MarginFraction) || block.Top <= pageHeight * MarginFraction;

    private static bool IsPageNumber(PdfTextBlock block) =>
        block.Lines.Count == 1 && PageNumber().IsMatch(block.Lines[0].Text);

    // A bare number opening or closing the line: "12 HISTORICAL SKETCH", "SUMMARY 83". Not "2." of
    // "2. Related Work", which is a section number.
    private static IEnumerable<int> EdgeNumbers(string line)
    {
        string[] tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length > 0 && BareNumber().IsMatch(tokens[0]))
        {
            yield return int.Parse(tokens[0]);
        }

        if (tokens.Length > 1 && BareNumber().IsMatch(tokens[^1]))
        {
            yield return int.Parse(tokens[^1]);
        }
    }

    private static bool SharesLine(PdfTextBlock block, PdfTextBlock pageNumber) =>
        block.Lines.Count == 1 && block.Bottom < pageNumber.Top && pageNumber.Bottom < block.Top;

    // Numbers are dropped, so "12 HISTORICAL SKETCH" and "14 HISTORICAL SKETCH" are one header, and
    // so are words of one or two letters, which is what OCR makes of a page number it misreads
    // ("HISTORICAL SKETCH IS" for 15). The words are sorted, because an OCR layer does not always
    // keep a header's words in order.
    private static string Signature(PdfTextBlock block) =>
        string.Join(' ', Word().Matches(string.Join(' ', block.Lines.Select(line => line.Text)).ToLowerInvariant())
            .Select(match => match.Value)
            .Where(word => word.Length > 2 && !RomanNumeral().IsMatch(word))
            .Order(StringComparer.Ordinal));

    [GeneratedRegex(@"^\W*(page\s+)?(\d+|[ivxlcdm]+)(\s+(of|/)\s+\d+)?\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex PageNumber();

    [GeneratedRegex(@"^\d{1,4}$")]
    private static partial Regex BareNumber();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Word();

    [GeneratedRegex(@"^[ivxlcdm]{1,6}$")]
    private static partial Regex RomanNumeral();
}
