using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Tests.Documents;

public class MarkdownReaderTests
{
    [Fact]
    public void ParseMarkdown_Heading_BecomesSentenceWithPeriod()
    {
        string markdown = "# Introduction\n\nSome text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
        Assert.Equal("Introduction.", blocks[0].Text);
        Assert.Equal(BlockKind.Paragraph, blocks[1].Kind);
        Assert.Equal("Some text.", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_HeadingAlreadyHasPeriod_NotDuplicated()
    {
        string markdown = "## Overview.\n\nText.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal("Overview.", blocks[0].Text);
        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
    }

    [Fact]
    public void ParseMarkdown_HeadingEndsWithQuestionMark_NotAddingPeriod()
    {
        string markdown = "### Why?\n\nBecause.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal("Why?", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_Link_ReadsAsText()
    {
        string markdown = "Visit [Google](https://google.com) for search.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Visit Google for search.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_ReferenceLink_ReadsAsText()
    {
        string markdown = "See [documentation][ref] here.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("See documentation here.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_CodeFence_IsSkipped()
    {
        string markdown = @"Before fence.

```python
def hello():
    print('world')
```

After fence.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Before fence.", blocks[0].Text);
        Assert.Equal("After fence.", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_CodeFenceWithTildes_IsSkipped()
    {
        string markdown = @"Before.

~~~
code here
~~~

After.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Before.", blocks[0].Text);
        Assert.Equal("After.", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_BoldEmphasis_NotReadAloud()
    {
        string markdown = "This is **bold** text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("This is bold text.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_BoldUnderscoreEmphasis_NotReadAloud()
    {
        string markdown = "This is __bold__ text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("This is bold text.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_ItalicEmphasis_NotReadAloud()
    {
        string markdown = "This is *italic* text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("This is italic text.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_ItalicUnderscoreEmphasis_NotReadAloud()
    {
        string markdown = "This is _italic_ text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("This is italic text.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_InlineCode_NotReadWithBackticks()
    {
        string markdown = "Use `console.log()` to debug.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Use console.log() to debug.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_UnorderedListMarker_NotReadAloud()
    {
        string markdown = @"- First item
- Second item
- Third item";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("First item Second item Third item", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_OrderedListMarker_NotReadAloud()
    {
        string markdown = @"1. First item
2. Second item
3. Third item";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("First item Second item Third item", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_AsteriskListMarker_NotReadAloud()
    {
        string markdown = @"* Item one
* Item two";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Item one Item two", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_PlusListMarker_NotReadAloud()
    {
        string markdown = @"+ Item one
+ Item two";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Item one Item two", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_BlankLinesSeparateParagraphs()
    {
        string markdown = @"First paragraph.

Second paragraph.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("First paragraph.", blocks[0].Text);
        Assert.Equal("Second paragraph.", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_HardWrappedLines_AreJoined()
    {
        string markdown = @"This is a long
paragraph that wraps
across multiple lines.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("This is a long paragraph that wraps across multiple lines.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_HeadingWithInlineMarkup_StripsBoth()
    {
        string markdown = "# **Bold Heading** with [link](url)";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
        Assert.Equal("Bold Heading with link.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_EmptyDocument_ReturnsNoBlocks()
    {
        string markdown = "";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Empty(blocks);
    }

    [Fact]
    public void ParseMarkdown_OnlyWhitespace_ReturnsNoBlocks()
    {
        string markdown = "   \n\n  \t  \n";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Empty(blocks);
    }

    [Fact]
    public void StripInlineMarkup_MultipleLinksInOneLine_StripsAll()
    {
        string input = "Visit [Google](https://google.com) or [Bing](https://bing.com).";

        string result = MarkdownReader.StripInlineMarkup(input);

        Assert.Equal("Visit Google or Bing.", result);
    }

    [Fact]
    public void StripInlineMarkup_MixedEmphasis_StripsAll()
    {
        string input = "This has **bold**, *italic*, and `code`.";

        string result = MarkdownReader.StripInlineMarkup(input);

        Assert.Equal("This has bold, italic, and code.", result);
    }
}
