using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Tests.Voices;

// The positions here are what real voices reported for the app's own SSML in the Read aloud spike
// (docs/read-aloud-word-timings-spike.md, `--probe`): OneCore Zira's cue first and last SSML indexes,
// and RHVoice Bdl's CharacterPosition and Text.
public sealed class WordPositionTests
{
    private static readonly string Emoji = char.ConvertFromUtf32(0x1F44D);

    // An &amp; is five SSML characters for one of text, so the word after it must not move on by four.
    [Fact]
    public void OneCore_AnEscapedAmpersand_DoesNotShiftTheWordAfterIt()
    {
        const string text = "Tom & Jerry ran. Then Tom & Jerry hid.";
        (int First, int Last)[] cues =
            [(85, 87), (89, 93), (95, 99), (101, 103), (112, 115), (117, 119), (121, 125), (127, 131), (133, 135)];

        Assert.Equal(["Tom", "&", "Jerry", "ran", "Then", "Tom", "&", "Jerry", "hid"], OneCoreWords(text, cues));
    }

    // OneCore doesn't speak "<" (no cue), but the &lt; before "4" still has to count as one character.
    [Fact]
    public void OneCore_AnEscapedLessThan_DoesNotShiftTheWordAfterIt()
    {
        const string text = "The gap is < 4 mm wide.";
        string ssml = Ssml.ForText(text, "en-US");
        int four = ssml.IndexOf("4 mm", StringComparison.Ordinal);
        int wide = ssml.IndexOf("wide", StringComparison.Ordinal);

        Assert.Equal(["4 mm", "wide"], OneCoreWords(text, [(four, four + 3), (wide, wide + 3)]));
    }

    // From a sentence holding an emoji, every OneCore position is one short: "Owners" came back as
    // ">Owner" and "liked" as " like". Each still has to light the word it reads.
    [Fact]
    public void OneCore_AnEmojiInTheSentence_StillLandsOnEachWord()
    {
        string text = $"Owners {Emoji} liked it.";
        (int First, int Last)[] cues = [(84, 89), (91, 92), (94, 98), (100, 101)];

        Assert.Equal(["Owners", Emoji, "liked", "it"], OneCoreWords(text, cues));
    }

    // The one-short drift carries on into later sentences, where it puts a sentence's first word on
    // the ">" of its <s> tag (">The" for "Then").
    [Fact]
    public void OneCore_AnEmojiInAnEarlierSentence_StillLandsOnTheFirstWordOfTheNext()
    {
        string text = $"Owners liked it. Then {Emoji} came. Then it ended.";
        (int First, int Last)[] cues =
            [(85, 90), (92, 96), (98, 99), (107, 110), (112, 113), (115, 118), (127, 130), (132, 133), (135, 139)];

        Assert.Equal(["Owners", "liked", "it", "Then", Emoji, "came", "Then", "it", "ended"], OneCoreWords(text, cues));
    }

    // With an &amp; before the emoji, the emoji's own sentence came back exact and the drift began at
    // the next: both have to land.
    [Fact]
    public void OneCore_AnEntityBeforeAnEmoji_StillLandsOnEachWord()
    {
        string text = $"Tom & Jerry {Emoji} ran. Then they hid.";
        (int First, int Last)[] cues =
            [(85, 87), (89, 93), (95, 99), (101, 102), (104, 106), (114, 117), (119, 122), (124, 126)];

        Assert.Equal(["Tom", "&", "Jerry", Emoji, "ran", "Then", "they", "hid"], OneCoreWords(text, cues));
    }

    // An entity after an emoji threw OneCore's positions out by -2 to -10 characters, so no word can be
    // trusted; an entity only before it, or an emoji alone, leaves the one-short drift TextRange corrects.
    [Theory]
    [InlineData("Owners {0} liked it. Tom said 'the A-list' & 'the B-list' won.", false)]
    [InlineData("Owners {0} liked it; the U.S. team (e.g. 'the A-list') scored.", false)]
    [InlineData("Tom & Jerry {0} ran. Then they hid.", true)]
    [InlineData("Owners {0} liked it. Then it ended.", true)]
    [InlineData("Tom & Jerry ran.", true)]
    public void OneCore_PositionsCanBeMapped_UnlessAnEntityFollowsAnEmoji(string format, bool expected)
    {
        string ssml = Ssml.ForText(string.Format(format, Emoji), "en-US");

        Assert.Equal(expected, OneCoreVoiceProvider.PositionsCanBeMapped(ssml));
    }

    // SAPI counts from where the sentence's text starts, through decoded text: "team" came back at 98,
    // where the raw SSML has "ist&apos; team", after the two &apos; before it in the sentence.
    [Fact]
    public void Sapi_OffsetsAfterTwoEntitiesInOneSentence_LandOnTheirWords()
    {
        const string text = "The 'A-list' team won.";
        (int Position, string Text)[] progress = [(85, "The"), (89, "'A-list'"), (98, "team"), (103, "won.")];

        Assert.Equal(["The", "'A-list'", "team", "won."], SapiWords(text, progress));
    }

    // The second sentence starts afresh, so its words are right again however many entities came before.
    [Fact]
    public void Sapi_AnEscapedAmpersand_DoesNotShiftTheWordAfterIt()
    {
        const string text = "Tom & Jerry ran. Then Tom & Jerry hid.";
        (int Position, string Text)[] progress =
        [
            (85, "Tom"), (89, "&"), (91, "Jerry"), (97, "ran."),
            (112, "Then"), (117, "Tom"), (121, "&"), (123, "Jerry"), (129, "hid."),
        ];

        Assert.Equal(["Tom", "&", "Jerry", "ran.", "Then", "Tom", "&", "Jerry", "hid."], SapiWords(text, progress));
    }

    // Microsoft's Desktop voices run at 16 kHz and RHVoice at 24 kHz, and SAPI times them as if the
    // 22,050 Hz output were at that rate: the end mark of a 10 s clip comes back at 13.78 s or 9.19 s.
    [Theory]
    [InlineData(10 * 22050 / 16000.0, 16000)]
    [InlineData(10 * 22050 / 24000.0, 24000)]
    [InlineData(10.0, 22050)]
    public void Sapi_TimeScale_IsTheVoicesOwnRateOverTheOutputs(double endMarkSeconds, int nativeRate)
    {
        double scale = SapiVoiceProvider.TimeScale(10 * 22050, TimeSpan.FromSeconds(endMarkSeconds));

        Assert.Equal(nativeRate / 22050.0, scale, precision: 12);
    }

    // Measured, the factor came out 0.727 for David Desktop where 16,000 / 22,050 is 0.7256: snapped
    // to the common rate, so the scale is exact rather than off by the measuring.
    [Fact]
    public void Sapi_TimeScale_SnapsANearlyRightFactorToTheCommonRate()
    {
        double scale = SapiVoiceProvider.TimeScale(1_000_000, TimeSpan.FromSeconds(1_000_000 / 22050.0 / 0.727));

        Assert.Equal(16000 / 22050.0, scale, precision: 12);
    }

    private static IEnumerable<string> OneCoreWords(string text, IEnumerable<(int First, int Last)> cues)
    {
        var ssml = new SsmlText(Ssml.ForText(text, "en-US"));
        List<WordTiming> words = cues
            .Select((cue, index) => OneCoreVoiceProvider.TextRange(ssml, cue.First, cue.Last) is (int start, int length)
                ? new WordTiming(index, start, length)
                : throw new Xunit.Sdk.XunitException($"Cue {cue} mapped to no text."))
            .ToList();
        return Ssml.WordsInText(words, text).Select(word => text.Substring(word.TextStart, word.TextLength));
    }

    private static IEnumerable<string> SapiWords(string text, IEnumerable<(int Position, string Text)> progress)
    {
        var ssml = new SsmlText(Ssml.ForText(text, "en-US"));
        List<WordTiming> words = progress
            .Select((word, index) => SapiVoiceProvider.TextStart(ssml, word.Position) is int start
                ? new WordTiming(index, start, word.Text.Length)
                : throw new Xunit.Sdk.XunitException($"Position {word.Position} mapped to no text."))
            .ToList();
        return Ssml.WordsInText(words, text).Select(word => text.Substring(word.TextStart, word.TextLength));
    }
}
