using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Tests.Documents;

public sealed class PdfParagraphsTests
{
    private const double Left = 50;
    private const double Right = 300;
    private const double Body = 10;

    // The body size is the one most characters are set in, so each test's body text outweighs the rest.
    private const string BodyText = "The body of the page, set in the size most of the document uses.";

    [Fact]
    public void Build_SmallTextSuchAsAFootnote_IsSkipped()
    {
        IReadOnlyList<DocumentBlock> blocks = Build(
            Block(Line(BodyText)),
            Block(Line("1 A footnote in small type.", size: 7)));

        Assert.Equal([BodyText], blocks.Select(block => block.Text));
    }

    [Fact]
    public void Build_CaptionBelowSmallChartLabels_IsSkipped()
    {
        IReadOnlyList<DocumentBlock> blocks = Build(
            Block(Line("Body text before the figure.")),
            Block(
                Line("0 10 20", size: 6),
                Line("iter. (1e4)", size: 6),
                Line("Figure 1. Training error on CIFAR-10.", size: 9)),
            Block(Line("Body text after it.")));

        Assert.Equal(["Body text before the figure.", "Body text after it."], blocks.Select(block => block.Text));
    }

    [Fact]
    public void Build_ShortBlockInLargerType_IsAHeading()
    {
        IReadOnlyList<DocumentBlock> blocks = Build(Block(Line("1. Introduction", size: 12)), Block(Line(BodyText)));

        Assert.Equal(
            [new DocumentBlock(BlockKind.Heading, "1. Introduction"), new DocumentBlock(BlockKind.Paragraph, BodyText)],
            blocks);
    }

    [Fact]
    public void Build_IndentedFirstLine_StartsAParagraph()
    {
        IReadOnlyList<DocumentBlock> blocks = Build(Block(
            Line("The first paragraph runs across the full width of"),
            Line("the column and ends here."),
            Line("A second one starts indented and runs on", left: Left + 15),
            Line("to the next line.")));

        Assert.Equal(
            ["The first paragraph runs across the full width of the column and ends here.",
                "A second one starts indented and runs on to the next line."],
            blocks.Select(block => block.Text));
    }

    [Fact]
    public void Build_LinesBesideADropCapital_StayOneParagraph()
    {
        // As OCR'd: the drop capital itself is lost, and its lines jitter a little to the right.
        IReadOnlyList<DocumentBlock> blocks = Build(Block(
            Line("EFORE applying the principles arrived at in the last", left: 57.2),
            Line("chapter to organic beings in a state of nature, we must", left: 61.3),
            Line("briefly discuss whether these latter are subject to any", left: 61.5),
            Line("variation. To treat this subject properly, a long catalogue"),
            Line("of dry facts ought to be given.")));

        Assert.Single(blocks);
    }

    [Fact]
    public void Build_SentenceEndingAtTheRightEdge_DoesNotEndTheParagraph()
    {
        // Justified text: a sentence that happens to end at the line end is not a paragraph break.
        IReadOnlyList<DocumentBlock> blocks = Build(Block(
            Line("This line is justified and ends a sentence."),
            Line("This one carries on the same paragraph and")));

        Assert.Single(blocks);
    }

    [Fact]
    public void Build_ShortLinesOfALabelList_AreSeparateParagraphs()
    {
        // As in the IPCC report: the block's widest line, which sets its right edge, comes last.
        IReadOnlyList<DocumentBlock> blocks = Build(Block(
            Line("The following abbreviations have been used:", right: 230),
            Line("SPM: Summary for Policymakers", right: 180),
            Line("TS: Technical Summary", right: 150),
            Line("Numbers denote specific chapters and sections of a report.")));

        Assert.Equal(
            ["The following abbreviations have been used:", "SPM: Summary for Policymakers", "TS: Technical Summary",
                "Numbers denote specific chapters and sections of a report."],
            blocks.Select(block => block.Text));
    }

    [Fact]
    public void Build_BulletedLines_AreSeparateParagraphsWithoutTheirBullets()
    {
        IReadOnlyList<DocumentBlock> blocks = Build(Block(
            Line("Three things matter to anyone who listens to a report:"),
            Line("• the voice", right: 120),
            Line("• the pauses between paragraphs", right: 220)));

        Assert.Equal(
            ["Three things matter to anyone who listens to a report:", "the voice", "the pauses between paragraphs"],
            blocks.Select(block => block.Text));
    }

    [Fact]
    public void Build_BulletMidSentence_IsAScanSpeckNotAList()
    {
        IReadOnlyList<DocumentBlock> blocks = Build(Block(
            Line("acquired would almost necessarily have differed. On the"),
            Line("• hypothesis of separate acts of creation the whole case"),
            Line("remains unintelligible.", right: 150)));

        Assert.Equal(
            "acquired would almost necessarily have differed. On the hypothesis of separate acts of creation the " +
                "whole case remains unintelligible.",
            Assert.Single(blocks).Text);
    }

    [Fact]
    public void Build_ShortLineEndingInAnEllipsis_EndsTheParagraph()
    {
        // Short enough to end a sentence's paragraph, not short enough to end one on a capital alone.
        IReadOnlyList<DocumentBlock> blocks = Build(Block(
            Line("The story ran on for some time before the narrator"),
            Line("simply let it trail away…", right: 220),
            Line("Then a new paragraph began, as paragraphs do.")));

        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void Build_ParagraphCutByAColumnBreak_ContinuesInLowerCase()
    {
        IReadOnlyList<DocumentBlock> blocks = Build(
            Block(Line("Many other visual recognition tasks have also")),
            Block(Line("greatly benefited from very deep models.")));

        Assert.Equal(
            ["Many other visual recognition tasks have also greatly benefited from very deep models."],
            blocks.Select(block => block.Text));
    }

    [Fact]
    public void Build_ParagraphCutMidLineBeforeACapital_Continues()
    {
        IReadOnlyList<DocumentBlock> blocks = Build(
            Block(
                Line("Our ensemble has 3.57% top-5 error on the full"),
                Line("width of the column right to the edge of the")),
            Block(Line("ImageNet test set, and won first place in the"), Line("competition.", right: 120)));

        Assert.Single(blocks);
    }

    [Fact]
    public void Build_LoneCapitalisedLineAfterAnUnfinishedParagraph_IsNotJoinedToIt()
    {
        // A heading set in body type, after a list of names that has no full stop.
        IReadOnlyList<DocumentBlock> blocks = Build(
            Block(
                Line("Paola Arias (Colombia), Mercedes Bustamante (Brazil), Ismail"),
                Line("Elgizouli (Sudan), Noureddine Yassaa (Algeria)")),
            Block(Line("Contributing Authors", right: 150)));

        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void Build_LigaturesAndSpacesLeftByADroppedMarker_AreTidied()
    {
        IReadOnlyList<DocumentBlock> blocks = Build(Block(Line("It is more di\uFB03cult to train , we \uFB01nd.")));

        Assert.Equal("It is more difficult to train, we find.", Assert.Single(blocks).Text);
    }

    private static IReadOnlyList<DocumentBlock> Build(params PdfTextBlock[] blocks) =>
        PdfParagraphs.Build([new PdfPageBlocks(800, blocks)]);

    private static PdfTextBlock Block(params PdfLine[] lines) => new(100, 200, lines);

    private static PdfLine Line(string text, double size = Body, double left = Left, double right = Right) =>
        new(text, left, right, size);
}
