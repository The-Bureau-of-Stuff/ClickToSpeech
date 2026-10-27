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
        string normalised = text.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] lines = normalised.Split('\n');

        List<DocumentBlock> blocks = [];
        List<string> currentParagraph = [];
        bool inCodeFence = false;

        foreach (string rawLine in lines)
        {
            string line = rawLine.TrimEnd();

            // Toggle code fence state
            if (CodeFence().IsMatch(line))
            {
                FinishParagraph(currentParagraph, blocks);
                inCodeFence = !inCodeFence;
                continue;
            }

            // Skip lines inside code fences
            if (inCodeFence)
            {
                continue;
            }

            // Blank line ends current paragraph
            if (string.IsNullOrWhiteSpace(line))
            {
                FinishParagraph(currentParagraph, blocks);
                continue;
            }

            // Heading: strip markers and treat as a sentence (will be a single-line paragraph)
            Match headingMatch = Heading().Match(line);
            if (headingMatch.Success)
            {
                FinishParagraph(currentParagraph, blocks);
                string headingText = headingMatch.Groups[1].Value.Trim();
                if (!string.IsNullOrEmpty(headingText))
                {
                    // Add period if not already ending in punctuation
                    if (!headingText.EndsWith('.') && !headingText.EndsWith('!') && !headingText.EndsWith('?'))
                    {
                        headingText += ".";
                    }
                    blocks.Add(new DocumentBlock(BlockKind.Heading, StripInlineMarkup(headingText)));
                }
                continue;
            }

            // Regular line: strip inline markup and add to current paragraph
            string stripped = StripInlineMarkup(line);
            if (!string.IsNullOrWhiteSpace(stripped))
            {
                currentParagraph.Add(stripped);
            }
        }

        // Finish any remaining paragraph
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

    // Strip inline markdown: links, emphasis, list markers
    public static string StripInlineMarkup(string text)
    {
        // Links: [text](url) or [text][ref] → text
        text = Link().Replace(text, "$1");

        // Emphasis: **bold**, __bold__, *italic*, _italic_ → plain text
        // The regex has two alternations, so either $1 or $2 will have the content
        text = Bold().Replace(text, m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        text = Italic().Replace(text, m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);

        // Inline code: `code` → code
        text = InlineCode().Replace(text, "$1");

        // List markers: strip leading -, *, +, or numbers with periods
        text = ListMarker().Replace(text, "");

        return text;
    }

    // ```language or ~~~language (with optional language identifier)
    [GeneratedRegex(@"^```|^~~~")]
    private static partial Regex CodeFence();

    // # Heading or ## Heading etc. (ATX-style headings)
    [GeneratedRegex(@"^#{1,6}\s+(.+)$")]
    private static partial Regex Heading();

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
}
