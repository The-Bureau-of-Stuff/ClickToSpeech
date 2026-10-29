namespace ClickToSpeech.App.ViewModels;

// The block of Document being heard, and the characters of the word spoken in that block's text.
// WordLength is 0 when no word is lit: the pause before a paragraph's first word, the moment before
// first audio, and throughout for a voice that reports no words (the paragraph alone is lit then).
public readonly record struct HeardText(DocumentItem Document, int Block, int WordStart, int WordLength);
