namespace ClickToSpeech.Core.Voices;

// The text an SSML string speaks: its elements' text in order, entities decoded, nothing between
// elements (so Ssml.ForText's sentences run together). Both engines report word positions as indexes
// into the SSML string, each in its own way, and the providers take them to indexes into this text;
// Ssml.WordsInText then takes those back to the text Ssml.ForText was given.
public sealed class SsmlText
{
    private readonly int[] textIndexes;

    public SsmlText(string ssml)
    {
        Ssml = ssml;
        textIndexes = new int[ssml.Length];
        int text = 0;
        int at = 0;
        while (at < ssml.Length)
        {
            if (ssml[at] == '<')
            {
                int close = ssml.IndexOf('>', at);
                int end = close < 0 ? ssml.Length : close + 1;
                textIndexes.AsSpan(at, end - at).Fill(-1);
                at = end;
                continue;
            }

            int width = 1;
            int semicolon = ssml[at] == '&' ? ssml.IndexOf(';', at) : -1;
            if (semicolon > at)
            {
                width = semicolon - at + 1;
            }

            textIndexes.AsSpan(at, width).Fill(text);
            text++;
            at += width;
        }
    }

    public string Ssml { get; }

    // The index in the text of the character that the SSML character at ssmlIndex encodes, every
    // character of an entity giving the one it stands for; -1 inside markup or outside the string.
    public int TextIndexAt(int ssmlIndex) =>
        ssmlIndex >= 0 && ssmlIndex < textIndexes.Length ? textIndexes[ssmlIndex] : -1;
}
