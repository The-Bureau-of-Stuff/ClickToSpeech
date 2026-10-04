namespace ClickToSpeech.Core.Documents;

public enum BlockKind
{
    Heading,
    Paragraph,
}

// One unit of a document's reading order, its whitespace already collapsed to single spaces.
public sealed record DocumentBlock(BlockKind Kind, string Text);
