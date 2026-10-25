using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Tests.Documents;

// Line boxes as Windows OCR returned them from a scanned letter, in pixels of a 2480 x 3508 render
// of an A4 page (0.24 points a pixel), y downwards.
public class OcrPageLayoutTests
{
    private const double PointsPerPixel = 842.0 / 3508;
    private const double PageHeight = 842;
    private const double BodySize = 12;

    // The engine read the list's numbers as a column of their own, before every item.
    [Fact]
    public void Build_ListNumbersReadAsAColumn_RejoinTheirItems()
    {
        PdfPageBlocks page = OcrPageLayout.Build(
        [
            new OcrTextLine("include:", 243, 2267, 406, 2304),
            new OcrTextLine("1.", 329, 2390, 368, 2428),
            new OcrTextLine("2.", 328, 2780, 369, 2818),
            new OcrTextLine("Final Specification (to be signed)", 414, 2381, 1160, 2436),
            new OcrTextLine("The detailed list of materials to be used.", 411, 2500, 2450, 2554),
            new OcrTextLine("Final Working Drawing (to be signed)", 414, 2772, 1271, 2825),
        ], PointsPerPixel, PageHeight, BodySize);

        Assert.Equal(
            ["include:", "1. Final Specification (to be signed)", "The detailed list of materials to be used.",
                "2. Final Working Drawing (to be signed)"],
            page.Blocks.SelectMany(block => block.Lines).Select(line => line.Text));
    }

    // The engine returned printed lines in pieces, one pair right to left. Apart, the shorter piece's
    // baseline reads as the text climbing back up, which split the paragraph mid-line.
    [Fact]
    public void Build_ALineReturnedInPieces_IsReadWholeInOrder()
    {
        PdfPageBlocks page = OcrPageLayout.Build(
        [
            new OcrTextLine("Page 2, line 3: the committee reviewed the figures.", 282, 550, 1782, 598),
            new OcrTextLine("Page 2,", 282, 652, 453, 699),
            new OcrTextLine("line 4:", 473, 652, 604, 691),
            new OcrTextLine("the committee reviewed the figures.", 622, 652, 1782, 701),
            new OcrTextLine("line 8: the committee reviewed the figures.", 473, 754, 1782, 803),
            new OcrTextLine("Page 2,", 282, 755, 453, 803),
        ], PointsPerPixel, PageHeight, BodySize);

        Assert.Equal(
            ["Page 2, line 3: the committee reviewed the figures.",
                "Page 2, line 4: the committee reviewed the figures.",
                "Page 2, line 8: the committee reviewed the figures."],
            Assert.Single(page.Blocks).Lines.Select(line => line.Text));
    }

    // A letterhead's logo, as tall as three lines of the address beside it and 194 px from it.
    [Fact]
    public void Build_ATallLogoBesideTheAddress_IsNotJoinedToIt()
    {
        PdfPageBlocks page = OcrPageLayout.Build(
        [
            new OcrTextLine("CAMERON", 212, 153, 1633, 295),
            new OcrTextLine("672 MAIN ROAD, ELTHAM, VIC, 3095", 1827, 149, 2564, 191),
        ], PointsPerPixel, PageHeight, BodySize);

        Assert.Equal(
            ["CAMERON", "672 MAIN ROAD, ELTHAM, VIC, 3095"],
            page.Blocks.SelectMany(block => block.Lines).Select(line => line.Text));
    }

    // "contract." has no tall letters, so its box is 33 px where the paragraph's lines are 55: sized
    // by its ink it would be dropped as small print, mid-paragraph.
    [Fact]
    public void Build_ALineOfShortLetters_IsStillReadWithItsParagraph()
    {
        PdfPageBlocks page = OcrPageLayout.Build(
        [
            new OcrTextLine("Drawings of the design of the home completed by a designer or", 416, 2890, 2541, 2946),
            new OcrTextLine("builder. These should be signed and form part of the", 415, 2961, 2571, 3017),
            new OcrTextLine("contract.", 413, 3051, 598, 3084),
        ], PointsPerPixel, PageHeight, BodySize);

        Assert.EndsWith("form part of the contract.", Assert.Single(PdfParagraphs.Build([page])).Text);
    }

    // A letter's price table scanned smaller than its other pages was dropped whole as small print.
    // Measured against its own page and given the document's body size, it is body text.
    [Fact]
    public void Build_APageScannedSmallerThanTheRest_IsStillRead()
    {
        var textPage = new PdfPageBlocks(PageHeight,
        [
            new PdfTextBlock(600, 640,
            [
                new PdfLine("A page with a text layer, set in thirteen point type, as most", 50, 500, 13),
                new PdfLine("of the document is.", 50, 200, 13),
            ]),
        ]);
        PdfPageBlocks smallScan = OcrPageLayout.Build(
        [
            new OcrTextLine("Final contract price statement for the project.", 400, 1000, 1200, 1040),
        ], PointsPerPixel, PageHeight, bodySize: 13);

        Assert.Equal(
            ["A page with a text layer, set in thirteen point type, as most of the document is.",
                "Final contract price statement for the project."],
            PdfParagraphs.Build([textPage, smallScan]).Select(block => block.Text));
    }

    [Fact]
    public void Build_ALineMuchTallerThanThePagesOwn_ReadsAsAHeading()
    {
        PdfPageBlocks page = OcrPageLayout.Build(
        [
            new OcrTextLine("Annual Statement", 240, 300, 1600, 420),
            new OcrTextLine("The first line of the letter runs across the page as body text.", 242, 600, 2500, 655),
            new OcrTextLine("The second line follows it at the same size, ending the paragraph.", 242, 670, 2400, 725),
        ], PointsPerPixel, PageHeight, BodySize);

        Assert.Equal(
            [BlockKind.Heading, BlockKind.Paragraph],
            PdfParagraphs.Build([page]).Select(block => block.Kind));
    }

    // RunningTextFilter judges the page margins in PDF points, y upwards.
    [Fact]
    public void Build_PlacesBlocksInPdfPointsWithYUpwards()
    {
        PdfTextBlock block = Assert.Single(OcrPageLayout.Build(
            [new OcrTextLine("Page footer text", 111, 3400, 900, 3440)], PointsPerPixel, PageHeight, BodySize).Blocks);

        Assert.Equal(PageHeight - 3440 * PointsPerPixel, block.Bottom, precision: 6);
        Assert.Equal(PageHeight - 3400 * PointsPerPixel, block.Top, precision: 6);
    }
}
