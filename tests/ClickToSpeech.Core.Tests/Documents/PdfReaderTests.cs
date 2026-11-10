using System.Text;
using ClickToSpeech.Core.Documents;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace ClickToSpeech.Core.Tests.Documents;

// End to end through real PDFs written with PdfPig's own builder, so the layout analysis runs on
// positioned glyphs rather than on hand-made blocks.
public sealed class PdfReaderTests : IDisposable
{
    private const double Size = 10;
    private const double Leading = 12;

    private readonly string path = Path.Combine(Path.GetTempPath(), $"PdfReaderTests-{Guid.NewGuid()}.pdf");

    public void Dispose() => File.Delete(path);

    [Fact]
    public void ReadBlocks_RunningHeaderAndPageNumbers_AreNotRead()
    {
        string[][] bodies =
        [
            ["Every page of this report has a running header and a", "number at the foot, and neither should be read."],
            ["The second page has the same header and its own", "number, which should not be read either."],
            ["The third page settles it: three pages with the same", "header make it a running header."],
        ];
        WritePdf(bodies.Length, (page, font, index) =>
        {
            page.AddText("The Bureau of Stuff annual report to members and friends", Size, new PdfPoint(50, 800), font);
            AddLines(page, font, 50, 600, bodies[index]);
            page.AddText($"{index + 1}", Size, new PdfPoint(290, 30), font);
        });

        Assert.Equal(
            bodies.Select(lines => string.Join(' ', lines)),
            PdfReader.ReadBlocks(path).Select(block => block.Text));
    }

    [Fact]
    public void ReadBlocks_WordBrokenAtALineEnd_IsReadWhole()
    {
        WritePdf(1, (page, font, _) => AddLines(page, font, 50, 600,
        [
            "Neither the running header nor the number at the foot of",
            "each page should ever be read aloud to the cus-",
            "tomer who is listening to the document.",
        ]));

        Assert.Equal(
            "Neither the running header nor the number at the foot of each page should ever be read aloud to the " +
                "customer who is listening to the document.",
            Assert.Single(PdfReader.ReadBlocks(path)).Text);
    }

    [Fact]
    public void ReadBlocks_TwoColumns_ReadsTheLeftColumnFirstWhateverTheContentOrder()
    {
        WritePdf(1, (page, font, _) =>
        {
            AddLines(page, font, 320, 700,
            [
                "the right-hand column, where",
                "the paragraph carries on and",
                "finally comes to an end with",
                "this sentence.",
            ]);
            AddLines(page, font, 50, 700,
            [
                "The left-hand column is read",
                "first, even though this file",
                "writes it second, and its last",
                "line runs on into",
            ]);
        });

        Assert.Equal(
            "The left-hand column is read first, even though this file writes it second, and its last line runs on " +
                "into the right-hand column, where the paragraph carries on and finally comes to an end with this " +
                "sentence.",
            Assert.Single(PdfReader.ReadBlocks(path)).Text);
    }

    [Fact]
    public void ReadBlocks_SubscriptAndFootnoteMarkerWrittenAfterTheirLine_SubscriptKeptMarkerDropped()
    {
        WritePdf(1, (page, font, _) =>
        {
            IReadOnlyList<Letter> before = page.AddText("Emissions of CO", Size, new PdfPoint(50, 600), font);
            IReadOnlyList<Letter> after = page.AddText(
                "rose sharply in the year", Size, new PdfPoint(before[^1].BoundingBox.Right + 8, 600), font);
            AddLines(page, font, 50, 600 - Leading, ["and kept on rising every year after that one too."]);

            // As some typesetters do: the line's small glyphs come after the whole line.
            page.AddText("2", 6, new PdfPoint(before[^1].BoundingBox.Right + 0.5, 598), font);
            page.AddText("3", 6, new PdfPoint(after[^1].BoundingBox.Right + 0.5, 605), font);
        });

        Assert.Equal(
            "Emissions of CO2 rose sharply in the year and kept on rising every year after that one too.",
            Assert.Single(PdfReader.ReadBlocks(path)).Text);
    }

    [Fact]
    public void ReadBlocks_RaisedOrdinalSuffix_IsGluedToItsNumber()
    {
        // Proportions from the IPCC report's "21st": 0.58 of the size, raised 0.34 em.
        WritePdf(1, (page, font, _) =>
        {
            IReadOnlyList<Letter> number = page.AddText("Early in the 21", Size, new PdfPoint(50, 600), font);
            IReadOnlyList<Letter> suffix = page.AddText(
                "st", 5.8, new PdfPoint(number[^1].BoundingBox.Right + 0.5, 603.4), font);
            page.AddText("century the climate", Size, new PdfPoint(suffix[^1].BoundingBox.Right + 3, 600), font);
            AddLines(page, font, 50, 600 - Leading, ["changed faster than in any century before it."]);
        });

        Assert.Equal(
            "Early in the 21st century the climate changed faster than in any century before it.",
            Assert.Single(PdfReader.ReadBlocks(path)).Text);
    }

    [Fact]
    public void ReadBlocks_OcrHeaderAboveTheText_IsSplitOffAndRemovedAsRunningText()
    {
        // An OCR page has no Docstrum blocks; only the gap below the header separates it from the text.
        string[] bodies = ["The first scanned page has its header above.", "The second scanned page has one too."];
        WritePdf(bodies.Length, (page, font, index) =>
        {
            page.SetTextRenderingMode(TextRenderingMode.Neither);
            page.AddText("HISTORICAL SKETCH", Size, new PdfPoint(150, 800), font);
            AddLines(page, font, 50, 720, [bodies[index], "It goes on to a second line of text."]);
        });

        Assert.Equal(
            bodies.Select(body => body + " It goes on to a second line of text."),
            PdfReader.ReadBlocks(path).Select(block => block.Text));
    }

    [Fact]
    public void ReadBlocks_OcrSpeckManyLinesTall_IsNotRead()
    {
        // A scanned rule or page edge, OCR'd as a capital I as tall as five lines of text.
        WritePdf(1, (page, font, _) =>
        {
            page.SetTextRenderingMode(TextRenderingMode.Neither);
            AddLines(page, font, 50, 600, ["The scanned text runs down the page", "beside a long printed rule."]);
            page.AddText("I", 60, new PdfPoint(20, 560), font);
        });

        Assert.Equal(
            "The scanned text runs down the page beside a long printed rule.",
            Assert.Single(PdfReader.ReadBlocks(path)).Text);
    }

    [Fact]
    public void ReadBlocks_OcrLayerWordsInSmallerRaisedBoxes_AreKeptInPlace()
    {
        // An OCR layer is invisible and sizes each word to its scanned box, so words come out
        // smaller or a little high without being superscripts. Every third word here would pass
        // for a footnote marker in visible text.
        string[] lines =
        [
            "The scanned page of an old book reads exactly",
            "as it was printed, though every word of its",
            "text layer has its own size and its own height.",
        ];
        double[] sizes = [10, 9, 7];
        double[] rises = [0, -0.5, 2.5];
        WritePdf(1, (page, font, _) =>
        {
            page.SetTextRenderingMode(TextRenderingMode.Neither);
            int wordIndex = 0;
            for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                double x = 50;
                foreach (string word in lines[lineIndex].Split(' '))
                {
                    int cycle = wordIndex++ % sizes.Length;
                    var position = new PdfPoint(x, 600 - lineIndex * Leading + rises[cycle]);
                    x = page.AddText(word, sizes[cycle], position, font)[^1].BoundingBox.Right + 3;
                }
            }
        });

        Assert.Equal(string.Join(' ', lines), Assert.Single(PdfReader.ReadBlocks(path)).Text);
    }

    [Fact]
    public void ReadBlocks_PageWithNoText_ReadsNothing()
    {
        WritePdf(1, (_, _, _) => { });

        Assert.Empty(PdfReader.ReadBlocks(path));
    }

    // A page tree claiming no pages: PdfPig reads both, Windows' loader refuses it (0x80048207,
    // measured on 2026-11-10). The blank page sends it to Windows for recognition.
    [Fact]
    public void ReadBlocks_TextPageAndBlankPageWindowsCannotOpen_ReadsTheText()
    {
        string[] lines = ["This page has text of its own, and the next page has none."];
        WritePdf(2, (page, font, index) =>
        {
            if (index == 0)
            {
                AddLines(page, font, 50, 600, lines);
            }
        });
        string pdf = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(pdf.Replace("/Count 2", "/Count 0")));

        Assert.Equal(string.Join(' ', lines), Assert.Single(PdfReader.ReadBlocks(path)).Text);
    }

    private void WritePdf(int pageCount, Action<PdfPageBuilder, PdfDocumentBuilder.AddedFont, int> drawPage)
    {
        using var builder = new PdfDocumentBuilder();
        PdfDocumentBuilder.AddedFont font = builder.AddStandard14Font(Standard14Font.Helvetica);
        for (int index = 0; index < pageCount; index++)
        {
            drawPage(builder.AddPage(PageSize.A4), font, index);
        }

        File.WriteAllBytes(path, builder.Build());
    }

    private static void AddLines(
        PdfPageBuilder page, PdfDocumentBuilder.AddedFont font, double left, double top, string[] lines)
    {
        for (int index = 0; index < lines.Length; index++)
        {
            page.AddText(lines[index], Size, new PdfPoint(left, top - index * Leading), font);
        }
    }
}
