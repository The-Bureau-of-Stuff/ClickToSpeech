using System.Text.RegularExpressions;
using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Synthesis;

// One segment per block, so every join falls on a paragraph or heading boundary and the pause
// there is chosen by SegmentJoiner, not left to the engine. A paragraph longer than the limit is
// cut between sentences, never inside one (spec §4.4). A single sentence over the limit stays
// whole: splitting it would be the audible fault the rule exists to prevent.
public static partial class Segmenter
{
    public const int DefaultMaxCharacters = 1500;

    public static IReadOnlyList<SpeechSegment> Split(IEnumerable<DocumentBlock> blocks, int maxCharacters = DefaultMaxCharacters)
    {
        var segments = new List<SpeechSegment>();
        foreach (DocumentBlock block in blocks)
        {
            if (block.Kind == BlockKind.Heading || block.Text.Length <= maxCharacters)
            {
                segments.Add(new SpeechSegment(block.Kind, block.Text));
                continue;
            }

            bool continues = false;
            foreach (string piece in PackSentences(SplitSentences(block.Text), maxCharacters))
            {
                segments.Add(new SpeechSegment(block.Kind, piece, continues));
                continues = true;
            }
        }

        return segments;
    }

    public static int CountSentences(string text) => SentenceEnds().Count(text) + 1;

    public static IReadOnlyList<string> SplitSentences(string text) => SentenceEnds().Split(text);

    private static IEnumerable<string> PackSentences(IEnumerable<string> sentences, int maxCharacters)
    {
        string current = "";
        foreach (string sentence in sentences)
        {
            if (current.Length > 0 && current.Length + 1 + sentence.Length > maxCharacters)
            {
                yield return current;
                current = "";
            }

            current = current.Length == 0 ? sentence : $"{current} {sentence}";
        }

        if (current.Length > 0)
        {
            yield return current;
        }
    }

    // The space after a sentence's closing punctuation, and any closing quote or bracket. Ssml marks
    // each piece as a sentence, which overrides the voice's own judgement (it read "Hyper-V." as an
    // initial and ran on into the next sentence), so a full stop that rarely ends one is left for the
    // voice to judge, as before: after an initial or dotted abbreviation standing alone ("F.",
    // "U.S.", "e.g."), after a title or label ("Dr.", "No."), or before a lowercase word ("etc. and").
    [GeneratedRegex(
        @"(?<=[.!?…][""'”’)\]]*)" +
        @"(?<!(?:^|\s)(?:\p{L}\.)+[""'”’)\]]*)" +
        @"(?<!\b(?:Mr|Mrs|Ms|Dr|Prof|St|Mt|Jr|Sr|No|Fig|vs)\.)" +
        @"\s+(?=[^\s\p{Ll}])")]
    private static partial Regex SentenceEnds();
}
