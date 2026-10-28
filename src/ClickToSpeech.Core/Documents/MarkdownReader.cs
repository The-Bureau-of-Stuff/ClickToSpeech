using System.Text.RegularExpressions;

namespace ClickToSpeech.Core.Documents;

// Spec §4.2: read with encoding detection, then strip markup — headings become sentences, links
// read as their text, code fences skipped.
public static partial class MarkdownReader
{
    public static IReadOnlyList<DocumentBlock> ReadBlocks(string path)
    {
        string text = PlainTextReader.Decode(File.ReadAllBytes(path));
        return ParseMarkdown(text);
    }

    // Strip markup: headings become sentences, links read as their text, code fences skipped, and
    // emphasis/list markers not read aloud.
    public static IReadOnlyList<DocumentBlock> ParseMarkdown(string text)
    {
        string normalised = PlainTextReader.NormaliseLineEndings(text);
        string[] lines = normalised.Split('\n');

        List<DocumentBlock> blocks = [];
        List<string> currentParagraph = [];
        bool inCodeFence = false;
        bool inHtmlComment = false;
        string? previousLine = null;

        for (int i = 0; i < lines.Length; i++)
        {
            string rawLine = lines[i];
            string line = rawLine.TrimEnd();
            string? nextLine = i + 1 < lines.Length ? lines[i + 1].TrimEnd() : null;

            if (CodeFence().IsMatch(line))
            {
                FinishParagraph(currentParagraph, blocks);
                inCodeFence = !inCodeFence;
                previousLine = line;
                continue;
            }

            if (inCodeFence)
            {
                previousLine = line;
                continue;
            }

            if (!inHtmlComment && line.Contains("<!--") && !line.Contains("-->"))
            {
                int commentStart = line.IndexOf("<!--");
                string textBefore = line.Substring(0, commentStart);
                if (!string.IsNullOrWhiteSpace(textBefore))
                {
                    string strippedBefore = StripInlineMarkup(textBefore);
                    if (!string.IsNullOrWhiteSpace(strippedBefore))
                    {
                        currentParagraph.Add(strippedBefore);
                    }
                }
                FinishParagraph(currentParagraph, blocks);
                inHtmlComment = true;
                previousLine = line;
                continue;
            }
            if (inHtmlComment)
            {
                if (line.Contains("-->"))
                {
                    inHtmlComment = false;
                    int commentEnd = line.IndexOf("-->") + 3;
                    if (commentEnd < line.Length)
                    {
                        string textAfter = line.Substring(commentEnd);
                        if (!string.IsNullOrWhiteSpace(textAfter))
                        {
                            line = textAfter;
                        }
                        else
                        {
                            previousLine = line;
                            continue;
                        }
                    }
                    else
                    {
                        previousLine = line;
                        continue;
                    }
                }
                else
                {
                    previousLine = line;
                    continue;
                }
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                FinishParagraph(currentParagraph, blocks);
                previousLine = line;
                continue;
            }

            if (HorizontalRule().IsMatch(line) && !IsSetextUnderline(previousLine, line))
            {
                FinishParagraph(currentParagraph, blocks);
                previousLine = line;
                continue;
            }

            if (TableDelimiter().IsMatch(line))
            {
                previousLine = line;
                continue;
            }

            if (ReferenceDefinition().IsMatch(line))
            {
                previousLine = line;
                continue;
            }

            if (nextLine != null && SetextUnderline().IsMatch(nextLine) &&
                !Heading().IsMatch(line) &&
                !ListMarker().IsMatch(line) &&
                !line.Contains('|') &&
                !Blockquote().IsMatch(line) &&
                !CodeFence().IsMatch(line))
            {
                string strippedLine = StripInlineMarkup(line);
                if (!string.IsNullOrWhiteSpace(strippedLine))
                {
                    currentParagraph.Add(strippedLine);
                }
                if (currentParagraph.Count > 0)
                {
                    string headingText = string.Join(" ", currentParagraph);
                    headingText = PlainTextReader.CollapseWhitespace(headingText);
                    headingText = EnsureHeadingEndsWithPunctuation(headingText);
                    blocks.Add(new DocumentBlock(BlockKind.Heading, headingText));
                    currentParagraph.Clear();
                    i++;
                    previousLine = nextLine;
                    continue;
                }
            }

            Match headingMatch = Heading().Match(line);
            if (headingMatch.Success)
            {
                FinishParagraph(currentParagraph, blocks);
                string headingText = headingMatch.Groups[1].Value.Trim();
                if (!string.IsNullOrEmpty(headingText))
                {
                    headingText = StripInlineMarkup(headingText);
                    headingText = EnsureHeadingEndsWithPunctuation(headingText);
                    blocks.Add(new DocumentBlock(BlockKind.Heading, headingText));
                }
                previousLine = line;
                continue;
            }

            Match listMatch = ListMarker().Match(line);
            if (listMatch.Success)
            {
                FinishParagraph(currentParagraph, blocks);
                string itemText = line.Substring(listMatch.Length);
                itemText = StripInlineMarkup(itemText);
                if (!string.IsNullOrWhiteSpace(itemText))
                {
                    blocks.Add(new DocumentBlock(BlockKind.Paragraph, itemText));
                }
                previousLine = line;
                continue;
            }

            if (line.Contains('|'))
            {
                FinishParagraph(currentParagraph, blocks);
                string rowText = StripInlineMarkup(line);
                rowText = PlainTextReader.CollapseWhitespace(rowText);
                if (!string.IsNullOrWhiteSpace(rowText))
                {
                    blocks.Add(new DocumentBlock(BlockKind.Paragraph, rowText));
                }
                previousLine = line;
                continue;
            }

            string stripped = StripInlineMarkup(line);
            if (!string.IsNullOrWhiteSpace(stripped))
            {
                currentParagraph.Add(stripped);
            }

            previousLine = line;
        }

        FinishParagraph(currentParagraph, blocks);

        return blocks;
    }

    private static void FinishParagraph(List<string> lines, List<DocumentBlock> blocks)
    {
        if (lines.Count == 0)
        {
            return;
        }

        string text = string.Join(" ", lines);
        text = PlainTextReader.CollapseWhitespace(text);
        if (!string.IsNullOrEmpty(text))
        {
            blocks.Add(new DocumentBlock(BlockKind.Paragraph, text));
        }

        lines.Clear();
    }

    private static string EnsureHeadingEndsWithPunctuation(string text)
    {
        if (!text.EndsWith('.') && !text.EndsWith('!') && !text.EndsWith('?'))
        {
            return text + ".";
        }
        return text;
    }

    // Strip inline markdown: list markers first (so * in *italic* isn't seen as a list),
    // then emphasis, links, images, code, blockquotes, table pipes, HTML comments and tags
    private static string StripInlineMarkup(string text)
    {
        text = ListMarker().Replace(text, "");
        text = AllBlockquotes().Replace(text, "");

        // Protect inline code content from HTML stripping by extracting it temporarily
        List<string> codeBlocks = [];
        text = InlineCode().Replace(text, m =>
        {
            codeBlocks.Add(m.Groups[1].Value);
            return $"\x00CODE{codeBlocks.Count - 1}\x00";
        });

        text = HtmlComment().Replace(text, " ");
        text = HtmlTag().Replace(text, " ");

        // Restore inline code content
        for (int i = 0; i < codeBlocks.Count; i++)
        {
            text = text.Replace($"\x00CODE{i}\x00", codeBlocks[i]);
        }

        text = Image().Replace(text, "$1");
        text = Link().Replace(text, "$1");

        // The regex has two alternations, so either $1 or $2 will have the content
        text = Bold().Replace(text, m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        text = Italic().Replace(text, m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);

        text = text.Replace("|", " ");

        return text;
    }

    // Setext underline only applies when the previous line wasn't empty
    private static bool IsSetextUnderline(string? previousLine, string currentLine)
    {
        return !string.IsNullOrWhiteSpace(previousLine) && SetextUnderline().IsMatch(currentLine);
    }

    // ```language or ~~~language (with optional indentation up to 3 spaces)
    [GeneratedRegex(@"^[ ]{0,3}(```|~~~)")]
    private static partial Regex CodeFence();

    // # Heading or ## Heading etc. (ATX-style headings)
    [GeneratedRegex(@"^#{1,6}\s+(.+)$")]
    private static partial Regex Heading();

    // Setext underline: === or --- (at least 3, optionally more)
    [GeneratedRegex(@"^(?:={3,}|-{3,})\s*$")]
    private static partial Regex SetextUnderline();

    // Horizontal rule: --- or *** or ___ (at least 3, with optional spaces between)
    [GeneratedRegex(@"^[ ]{0,3}(?:(?:-\s*){3,}|(?:\*\s*){3,}|(?:_\s*){3,})$")]
    private static partial Regex HorizontalRule();

    // Table delimiter row: |---|---| or |---| (single or multi-column)
    [GeneratedRegex(@"^\|?\s*:?-+:?\s*(?:\|\s*:?-+:?\s*)*\|?\s*$")]
    private static partial Regex TableDelimiter();

    // > blockquote markers (including nested > >)
    [GeneratedRegex(@"^>\s*")]
    private static partial Regex Blockquote();

    // All leading > markers (strips nested blockquotes in one pass)
    [GeneratedRegex(@"^(?:>\s*)+")]
    private static partial Regex AllBlockquotes();

    // ![alt](url) or ![alt][ref] or ![alt][]
    [GeneratedRegex(@"!\[([^\]]*)\](?:\([^\)]+\)|\[[^\]]*\])")]
    private static partial Regex Image();

    // [text](url) or [text][ref]
    [GeneratedRegex(@"\[([^\]]+)\](?:\([^\)]+\)|\[[^\]]*\])")]
    private static partial Regex Link();

    // **text** or __text__
    [GeneratedRegex(@"\*\*(.+?)\*\*|__(.+?)__")]
    private static partial Regex Bold();

    // *text* or _text_ (but not in the middle of words)
    [GeneratedRegex(@"(?<!\w)\*(.+?)\*(?!\w)|(?<!\w)_(.+?)_(?!\w)")]
    private static partial Regex Italic();

    // `code`
    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex InlineCode();

    // Leading list markers: -, *, +, or 1. 2. etc.
    [GeneratedRegex(@"^\s*(?:[-*+]|\d+\.)\s+")]
    private static partial Regex ListMarker();

    // HTML comments: <!-- ... -->
    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex HtmlComment();

    // HTML tags: <tag>, </tag>, <tag attr="value">
    [GeneratedRegex(@"</?[a-zA-Z][^>]*>")]
    private static partial Regex HtmlTag();

    // Reference definition: [ref]: url "optional title"
    [GeneratedRegex(@"^\s*\[[^\]]+\]:\s+\S+")]
    private static partial Regex ReferenceDefinition();
}
