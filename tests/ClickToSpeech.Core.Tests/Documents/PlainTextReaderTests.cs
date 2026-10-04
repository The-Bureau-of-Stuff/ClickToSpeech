using System.Text;
using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Tests.Documents;

public class PlainTextReaderTests
{
    [Fact]
    public void Decode_Utf16LittleEndianBom_IsReadAsUtf16()
    {
        byte[] bytes = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("café")];

        Assert.Equal("café", PlainTextReader.Decode(bytes));
    }

    [Fact]
    public void Decode_Utf8BomIsNotPartOfTheText()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Light")];

        Assert.Equal("Light", PlainTextReader.Decode(bytes));
    }

    [Fact]
    public void Decode_Utf8WithoutBom_IsReadAsUtf8()
    {
        Assert.Equal("A Coruña", PlainTextReader.Decode(Encoding.UTF8.GetBytes("A Coruña")));
    }

    // Assumes a Western European system codepage (1252), as on the dev machine: 0xE9 is "é" there,
    // and on its own it is invalid UTF-8, so a reader that stopped at UTF-8 would show U+FFFD.
    [Fact]
    public void Decode_InvalidUtf8_IsReadAsTheSystemCodepage()
    {
        Assert.Equal("café", PlainTextReader.Decode([0x63, 0x61, 0x66, 0xE9]));
    }

    [Fact]
    public void SplitParagraphs_JoinsHardWrappedLines_AndSplitsAtBlankLines()
    {
        IReadOnlyList<DocumentBlock> blocks = PlainTextReader.SplitParagraphs(
            "The first paragraph\r\nwraps here.\r\n\r\nThe second one\nwraps too.\n \t\nThird.");

        Assert.Equal(
            ["The first paragraph wraps here.", "The second one wraps too.", "Third."],
            blocks.Select(block => block.Text));
        Assert.All(blocks, block => Assert.Equal(BlockKind.Paragraph, block.Kind));
    }

    [Fact]
    public void SplitParagraphs_WithNoBlankLineAnywhere_TreatsEachLineAsAParagraph()
    {
        IReadOnlyList<DocumentBlock> blocks = PlainTextReader.SplitParagraphs("One line.\nAnother line.\n");

        Assert.Equal(["One line.", "Another line."], blocks.Select(block => block.Text));
    }
}
