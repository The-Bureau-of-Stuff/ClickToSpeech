using System.Text.RegularExpressions;

namespace ClickToSpeech.Core.Documents;

// Joins a printed line to the next, deciding what a hyphen at the end of the line was.
//
// "cus-" + "tomer" is a word the typesetter broke, and must be read as "customer"; "high-" + "level"
// is a hyphenated compound that happened to fall at a line end. The document itself is the
// dictionary: a word spelled whole elsewhere in it was broken, a compound spelled with its hyphen
// elsewhere was not. When the document is silent, two halves that are both words on their own are
// read as a compound and anything else ("learn-" + "ing") as a broken word.
public sealed partial class LineJoiner
{
    private const char SoftHyphen = '\u00AD';

    // "mid- and low-latitude": a hyphen left hanging before a conjunction belongs to the next word.
    private static readonly HashSet<string> SuspendedHyphenFollowers = ["and", "or", "to"];

    private static readonly char[] TokenPunctuation = ".,;:!?\"'()[]{}“”‘’«»".ToCharArray();

    private readonly HashSet<string> vocabulary;

    // Every line of the document in reading order, so the vocabulary sees the whole text. A word
    // broken at a line end is left out of it: its halves ("it-" / "erative") are fragments, and
    // "it" plus "erative" would otherwise pass for a compound of two words.
    public LineJoiner(IEnumerable<string> lines)
    {
        vocabulary = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool previousLineBroken = false;
        foreach (string line in lines)
        {
            // "low/mid/high-level" holds three words, and "high-level" is the one a break would split.
            string[] tokens = line.Split([' ', '/'], StringSplitOptions.RemoveEmptyEntries);
            for (int index = 0; index < tokens.Length; index++)
            {
                bool brokenAtLineEnd = index == tokens.Length - 1 && EndsWithHyphen(tokens[index]);
                bool restOfBrokenWord = index == 0 && previousLineBroken;
                if (!brokenAtLineEnd && !restOfBrokenWord)
                {
                    vocabulary.Add(tokens[index].Trim(TokenPunctuation));
                }
            }

            previousLineBroken = tokens.Length > 0 && EndsWithHyphen(tokens[^1]);
        }
    }

    public string Join(string text, string nextLine)
    {
        if (text.Length == 0)
        {
            return nextLine;
        }

        if (text[^1] == SoftHyphen)
        {
            return text[..^1] + nextLine;
        }

        if (!EndsWithHyphen(text) || text.Length < 2 || !char.IsLetterOrDigit(text[^2]))
        {
            return text + " " + nextLine;
        }

        string head = LastWord().Match(text[..^1]).Value;
        string tail = FirstWord().Match(nextLine).Value;
        if (head.Length == 0 || tail.Length == 0 || !char.IsLower(tail[0]) || !char.IsLetter(text[^2]))
        {
            // "1990-" + "2000", "Anglo-" + "Saxon": the hyphen is part of the text.
            return text + nextLine;
        }

        if (vocabulary.Contains(head + tail))
        {
            return text[..^1] + nextLine;
        }

        if (SuspendedHyphenFollowers.Contains(tail))
        {
            return text + " " + nextLine;
        }

        if (vocabulary.Contains(head + "-" + tail) || (vocabulary.Contains(head) && vocabulary.Contains(tail)))
        {
            return text + nextLine;
        }

        return text[..^1] + nextLine;
    }

    public static bool EndsWithHyphen(string text) => text.Length > 0 && text[^1] is '-' or '\u2010' or SoftHyphen;

    [GeneratedRegex(@"\p{L}+$")]
    private static partial Regex LastWord();

    [GeneratedRegex(@"^\p{L}+")]
    private static partial Regex FirstWord();
}
