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
    public void ParseMarkdown_SetextHeading_BecomesSentence()
    {
        string markdown = "Title Here\n=========\n\nBody text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
        Assert.Equal("Title Here.", blocks[0].Text);
        Assert.Equal("Body text.", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_SetextHeadingWithDashes_BecomesSentence()
    {
        string markdown = "Subtitle\n---\n\nText.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
        Assert.Equal("Subtitle.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_HorizontalRule_IsSkipped()
    {
        string markdown = "Before rule.\n\n---\n\nAfter rule.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Before rule.", blocks[0].Text);
        Assert.Equal("After rule.", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_HorizontalRuleWithAsterisks_IsSkipped()
    {
        string markdown = "Before.\n\n***\n\nAfter.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Before.", blocks[0].Text);
        Assert.Equal("After.", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_HorizontalRuleWithUnderscores_IsSkipped()
    {
        string markdown = "Before.\n\n___\n\nAfter.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Before.", blocks[0].Text);
        Assert.Equal("After.", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_DashesAfterParagraphLine_TreatedAsSetextNotRule()
    {
        string markdown = "This is a heading\n---\n\nNot deleted.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
        Assert.Equal("This is a heading.", blocks[0].Text);
        Assert.Equal("Not deleted.", blocks[1].Text);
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
    public void ParseMarkdown_Image_ReadsAltText()
    {
        string markdown = "Here is ![a diagram](diagram.png) for reference.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Here is a diagram for reference.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_Blockquote_MarkerStripped()
    {
        string markdown = "> This is quoted text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("This is quoted text.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_NestedBlockquote_MarkersStripped()
    {
        string markdown = "> > Deeply quoted.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Deeply quoted.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_Table_ReadsCellTextWithoutPipes()
    {
        string markdown = "| Name | Age |\n|------|-----|\n| Alice | 30 |";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Name Age", blocks[0].Text.Trim());
        Assert.Equal("Alice 30", blocks[1].Text.Trim());
    }

    [Fact]
    public void ParseMarkdown_TableDelimiterRow_IsSkipped()
    {
        string markdown = "| Header |\n|--------|\n| Data |";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Header", blocks[0].Text.Trim());
        Assert.Equal("Data", blocks[1].Text.Trim());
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
    public void ParseMarkdown_IndentedCodeFence_IsSkipped()
    {
        string markdown = "Before.\n\n   ```\n   code\n   ```\n\nAfter.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Before.", blocks[0].Text);
        Assert.Equal("After.", blocks[1].Text);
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
    public void ParseMarkdown_ListItemWithAsteriskAndEmphasis_MarkerRemovedBeforeEmphasis()
    {
        string markdown = "* one *two*";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("one two", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_UnorderedListItems_EachIsSeparateBlock()
    {
        string markdown = @"- First item
- Second item
- Third item";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(3, blocks.Count);
        Assert.Equal("First item", blocks[0].Text);
        Assert.Equal("Second item", blocks[1].Text);
        Assert.Equal("Third item", blocks[2].Text);
    }

    [Fact]
    public void ParseMarkdown_OrderedListItems_EachIsSeparateBlock()
    {
        string markdown = @"1. First item
2. Second item
3. Third item";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(3, blocks.Count);
        Assert.Equal("First item", blocks[0].Text);
        Assert.Equal("Second item", blocks[1].Text);
        Assert.Equal("Third item", blocks[2].Text);
    }

    [Fact]
    public void ParseMarkdown_AsteriskListItems_EachIsSeparateBlock()
    {
        string markdown = @"* Item one
* Item two";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Item one", blocks[0].Text);
        Assert.Equal("Item two", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_PlusListItems_EachIsSeparateBlock()
    {
        string markdown = @"+ Item one
+ Item two";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Item one", blocks[0].Text);
        Assert.Equal("Item two", blocks[1].Text);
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
    public void ParseMarkdown_MultipleLinksInOneLine_StripsAll()
    {
        string markdown = "Visit [Google](https://google.com) or [Bing](https://bing.com).";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Visit Google or Bing.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_MixedEmphasis_StripsAll()
    {
        string markdown = "This has **bold**, *italic*, and `code`.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("This has bold, italic, and code.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_ListItemFollowedByDashes_NotTreatedAsSetextHeading()
    {
        string markdown = @"- apples
---";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal(BlockKind.Paragraph, blocks[0].Kind);
        Assert.Equal("apples", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_MultiLineSetextHeading_WholeTextBecomesHeading()
    {
        string markdown = @"This is a
multi-line heading
===";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
        Assert.Equal("This is a multi-line heading.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_SingleLineHtmlComment_IsNotReadAloud()
    {
        string markdown = "<!-- Brief description of the application -->";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Empty(blocks);
    }

    [Fact]
    public void ParseMarkdown_MultipleHtmlCommentsOnOneLine_AreNotReadAloud()
    {
        string markdown = "Text <!-- comment1 --> middle <!-- comment2 --> end.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Text middle end.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_HtmlCommentInMiddleOfSentence_KeepsTextAroundIt()
    {
        string markdown = "This is <!-- a comment --> some text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("This is some text.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_MultiLineHtmlComment_IsNotReadAloud()
    {
        string markdown = @"Before
<!-- This comment
spans multiple
lines -->
After";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Before", blocks[0].Text);
        Assert.Equal("After", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_HtmlCommentInsideCodeFence_IsKept()
    {
        string markdown = @"```
<!-- This is code -->
```";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Empty(blocks);
    }

    [Fact]
    public void ParseMarkdown_HtmlCommentInsideInlineCode_IsKept()
    {
        string markdown = "Use `<!-- comment -->` in HTML.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Use <!-- comment --> in HTML.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_HtmlTags_StrippedButContentKept()
    {
        string markdown = "This is <strong>bold</strong> and <em>italic</em> text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("This is bold and italic text.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_SelfClosingHtmlTags_AreStripped()
    {
        string markdown = "Line one<br>Line two<br/>Line three";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Line one Line two Line three", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_HtmlTagsWithAttributes_AreStripped()
    {
        string markdown = "<span class=\"highlight\">Important</span> text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Important text.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_LessThanNotTag_IsKept()
    {
        string markdown = "a < b and c <3 you.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("a < b and c <3 you.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_ReferenceStyleImage_ReadsAltText()
    {
        string markdown = "See ![diagram][ref] for details.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("See diagram for details.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_ReferenceStyleImageEmptyRef_ReadsAltText()
    {
        string markdown = "Here is ![the chart][] shown.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("Here is the chart shown.", blocks[0].Text);
    }

    [Fact]
    public void ParseMarkdown_ReferenceDefinition_IsNotReadAloud()
    {
        string markdown = @"See the [link][ref].

[ref]: https://example.com ""Title""

More text.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("See the link.", blocks[0].Text);
        Assert.Equal("More text.", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_MidLineHtmlCommentStart_KeepsTextBefore()
    {
        string markdown = @"Some text <!-- note
more comment -->
more text";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Equal(2, blocks.Count);
        Assert.Equal("Some text", blocks[0].Text);
        Assert.Equal("more text", blocks[1].Text);
    }

    [Fact]
    public void ParseMarkdown_MidLineHtmlCommentEnd_KeepsTextAfter()
    {
        string markdown = @"<!-- comment
spans lines --> more text here.";

        IReadOnlyList<DocumentBlock> blocks = MarkdownReader.ParseMarkdown(markdown);

        Assert.Single(blocks);
        Assert.Equal("more text here.", blocks[0].Text);
    }
}
