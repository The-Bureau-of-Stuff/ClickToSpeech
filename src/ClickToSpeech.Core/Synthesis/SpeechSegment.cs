using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Synthesis;

// One synthesiser call. ContinuesParagraph marks the second and later pieces of a paragraph too
// long for one call, which join with a sentence-length pause rather than a paragraph one.
public sealed record SpeechSegment(BlockKind Kind, string Text, bool ContinuesParagraph = false);
