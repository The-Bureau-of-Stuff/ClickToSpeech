using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Tests.Documents;

public sealed class RunningTextFilterTests
{
    private const double PageHeight = 800;
    private const double HeaderY = 770;
    private const double FooterY = 20;
    private const double BodyY = 400;

    [Fact]
    public void RemoveFrom_HeaderRepeatedOnEveryPage_IsRemovedWhateverItsPageNumber()
    {
        const string header = "The Bureau of Stuff annual report to its members, page";
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom(
            [Block($"{header} 1", HeaderY), Block("First page body.", BodyY)],
            [Block($"{header} 2", HeaderY), Block("Second page body.", BodyY)],
            [Block($"{header} 3", HeaderY), Block("Third page body.", BodyY)]);

        Assert.Equal(["First page body.", "Second page body.", "Third page body."], Texts(pages));
    }

    [Fact]
    public void RemoveFrom_HeaderWhoseWordsAnOcrLayerReordered_IsStillOneHeader()
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom(
            [Block("HISTORICAL SKETCH", HeaderY), Block("One.", BodyY)],
            [Block("SKETCH HISTORICAL", HeaderY), Block("Two.", BodyY)],
            [Block("HISTORICAL SKETCH", HeaderY), Block("Three.", BodyY)]);

        Assert.Equal(["One.", "Two.", "Three."], Texts(pages));
    }

    [Fact]
    public void RemoveFrom_SectionHeaderOnTwoPages_IsRemovedButOtherMarginTextKept()
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom(
            [Block("INDIVIDUAL DIFFERENCES", HeaderY), Block("One.", BodyY)],
            [Block("INDIVIDUAL DIFFERENCES SB", HeaderY), Block("Two.", BodyY)],
            [Block("DOUBTFUL SPECIES", HeaderY), Block("Three.", BodyY)]);

        Assert.Equal(["One.", "Two.", "DOUBTFUL SPECIES", "Three."], Texts(pages));
    }

    [Theory]
    [InlineData("12")]
    [InlineData("iv")]
    [InlineData("- 7 -")]
    [InlineData("Page 3 of 40")]
    public void RemoveFrom_PageNumberInTheMargin_IsRemovedEvenOnce(string pageNumber)
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom([Block("Body.", BodyY), Block(pageNumber, FooterY)]);

        Assert.Equal(["Body."], Texts(pages));
    }

    [Fact]
    public void RemoveFrom_HeaderOnTheSameLineAsAPageNumber_IsRemovedEvenOnce()
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom(
            [Block("12", HeaderY), Block("THE ORIGIN OF SPECIES", HeaderY), Block("Body.", BodyY)]);

        Assert.Equal(["Body."], Texts(pages));
    }

    [Fact]
    public void RemoveFrom_HeaderWithItsPageNumberOnTwoPages_IsRemoved()
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom(
            [Block("12 HISTORICAL SKETCH", HeaderY), Block("One.", BodyY)],
            [Block("HISTORICAL SKETCH 13", HeaderY), Block("Two.", BodyY)]);

        Assert.Equal(["One.", "Two."], Texts(pages));
    }

    [Fact]
    public void RemoveFrom_HeadersThatEachAppearOnceWithTheirPageNumber_AreRemoved()
    {
        // A book whose section headers change every page: only the page numbers show they are headers.
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom(
            [Block("82 ORIGIN OF SPECIES", HeaderY), Block("One.", BodyY)],
            [Block("NATURE OF THE CHECKS 83", HeaderY), Block("Two.", BodyY)],
            [Block("84 STRUGGLE FOR LIFE", HeaderY), Block("Three.", BodyY)]);

        Assert.Equal(["One.", "Two.", "Three."], Texts(pages));
    }

    [Fact]
    public void RemoveFrom_NumberedHeadingInADocumentWithKnownPageNumbers_IsKept()
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom(
            [Block("Chapter 7", HeaderY), Block("One.", BodyY), Block("1", FooterY)],
            [Block("Two.", BodyY), Block("2", FooterY)],
            [Block("Three.", BodyY), Block("3", FooterY)]);

        Assert.Equal(["Chapter 7", "One.", "Two.", "Three."], Texts(pages));
    }

    [Theory]
    [InlineData("2. Related Work")]
    [InlineData("Chapter 4")]
    public void RemoveFrom_NumberedHeadingAtTheTopOfAColumnOnce_IsKept(string heading)
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom([Block(heading, HeaderY), Block("Body.", BodyY)]);

        Assert.Equal([heading, "Body."], Texts(pages));
    }

    [Fact]
    public void RemoveFrom_ChapterHeadingWithARomanNumeralInTheMargin_IsKept()
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom([Block("CHAPTER IV", HeaderY), Block("Body.", BodyY)]);

        Assert.Equal(["CHAPTER IV", "Body."], Texts(pages));
    }

    [Fact]
    public void RemoveFrom_SectionLabelAtTheTopOfAPage_IsKeptThoughPageNumbersRepeat()
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom(
            [Block("A.2.4", HeaderY), Block("Body.", BodyY), Block("6", FooterY)],
            [Block("Body.", BodyY), Block("7", FooterY)]);

        Assert.Equal(["A.2.4", "Body.", "Body."], Texts(pages));
    }

    [Fact]
    public void RemoveFrom_RepeatedTextInTheBody_IsKept()
    {
        IReadOnlyList<PdfPageBlocks> pages = RemoveFrom(
            [Block("See Figure 2.", BodyY)],
            [Block("See Figure 2.", BodyY)],
            [Block("See Figure 2.", BodyY), Block("7", BodyY - 20)]);

        Assert.Equal(["See Figure 2.", "See Figure 2.", "See Figure 2.", "7"], Texts(pages));
    }

    private static IReadOnlyList<PdfPageBlocks> RemoveFrom(params PdfTextBlock[][] pages) =>
        RunningTextFilter.RemoveFrom(pages.Select(blocks => new PdfPageBlocks(PageHeight, blocks)).ToList());

    private static PdfTextBlock Block(string text, double bottom) =>
        new(bottom, bottom + 10, [new PdfLine(text, 50, 550, 10)]);

    private static IEnumerable<string> Texts(IEnumerable<PdfPageBlocks> pages) =>
        pages.SelectMany(page => page.Blocks).Select(block => block.Lines[0].Text);
}
