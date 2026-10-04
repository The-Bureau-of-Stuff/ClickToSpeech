using ClickToSpeech.Core.Documents;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace ClickToSpeech.Core.Tests.Documents;

public sealed class DocxReaderTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"DocxReaderTests-{Guid.NewGuid()}.docx");

    public void Dispose() => File.Delete(path);

    [Fact]
    public void ReadBlocks_HeadingStyleWithATranslatedId_IsAHeading()
    {
        // German Word's id for "heading 1"; only the style name is the same in every language.
        WriteDocument(
            [new Style(new StyleName { Val = "heading 1" }) { Type = StyleValues.Paragraph, StyleId = "berschrift1" }],
            StyledParagraph("berschrift1", "Die Geschichte"),
            new Paragraph(new Run(new Text("Normal text."))));

        Assert.Equal(
            [new DocumentBlock(BlockKind.Heading, "Die Geschichte"), new DocumentBlock(BlockKind.Paragraph, "Normal text.")],
            DocxReader.ReadBlocks(path));
    }

    [Fact]
    public void ReadBlocks_StyleBasedOnAHeading_IsAHeading()
    {
        WriteDocument(
            [
                new Style(new StyleName { Val = "heading 2" }) { Type = StyleValues.Paragraph, StyleId = "Heading2" },
                new Style(new StyleName { Val = "My Heading" }, new BasedOn { Val = "Heading2" })
                {
                    Type = StyleValues.Paragraph,
                    StyleId = "MyHeading",
                },
            ],
            StyledParagraph("MyHeading", "Custom"));

        Assert.Equal(BlockKind.Heading, Assert.Single(DocxReader.ReadBlocks(path)).Kind);
    }

    [Fact]
    public void ReadBlocks_SkipsTrackedDeletionsTablesAndEmptyParagraphs()
    {
        WriteDocument(
            [],
            new Paragraph(
                new Run(new Text("Kept")),
                new DeletedRun(new Run(new DeletedText("removed"))),
                new Run(new TabChar(), new Text("text"))),
            new Paragraph(),
            new Table(new TableRow(new TableCell(new Paragraph(new Run(new Text("cell")))))),
            new Paragraph(new Run(new Text("After the table."))));

        Assert.Equal(
            ["Kept text", "After the table."],
            DocxReader.ReadBlocks(path).Select(block => block.Text));
    }

    private static Paragraph StyledParagraph(string styleId, string text) =>
        new(new ParagraphProperties(new ParagraphStyleId { Val = styleId }), new Run(new Text(text)));

    private void WriteDocument(IEnumerable<Style> styles, params OpenXmlElement[] bodyElements)
    {
        using WordprocessingDocument document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        MainDocumentPart main = document.AddMainDocumentPart();
        main.Document = new Document(new Body(bodyElements));
        main.AddNewPart<StyleDefinitionsPart>().Styles = new Styles(styles);
    }
}
