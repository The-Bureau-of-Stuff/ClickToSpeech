using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Tests.Documents;

public sealed class LineJoinerTests
{
    [Fact]
    public void Join_WordSpelledWholeElsewhere_DropsTheHyphen()
    {
        var joiner = new LineJoiner(["every customer counts", "the cus-", "tomer said"]);

        Assert.Equal("the customer said", joiner.Join("the cus-", "tomer said"));
    }

    [Fact]
    public void Join_CompoundSpelledWithItsHyphenElsewhere_KeepsTheHyphen()
    {
        var joiner = new LineJoiner(["a well-known fact", "is well-", "known here"]);

        Assert.Equal("is well-known here", joiner.Join("is well-", "known here"));
    }

    [Fact]
    public void Join_BothHalvesAreWordsOfTheDocument_KeepsTheHyphen()
    {
        var joiner = new LineJoiner(["a high wall at sea level", "low/mid/high-", "level features"]);

        Assert.Equal("low/mid/high-level features", joiner.Join("low/mid/high-", "level features"));
    }

    [Fact]
    public void Join_FragmentAfterABreakIsNotTakenForAWord()
    {
        // "it" is a word and "erative" opens the next line; read as two words they look like a compound.
        var joiner = new LineJoiner(["it is", "follows the it-", "erative method"]);

        Assert.Equal("follows the iterative method", joiner.Join("follows the it-", "erative method"));
    }

    [Fact]
    public void Join_UnknownHalves_DropsTheHyphen()
    {
        var joiner = new LineJoiner(["learn-", "ing to read"]);

        Assert.Equal("learning to read", joiner.Join("learn-", "ing to read"));
    }

    [Fact]
    public void Join_HyphenBeforeAConjunction_StaysHangingWithItsSpace()
    {
        var joiner = new LineJoiner(["in mid-", "and low latitudes"]);

        Assert.Equal("in mid- and low latitudes", joiner.Join("in mid-", "and low latitudes"));
    }

    [Theory]
    [InlineData("the Anglo-", "Saxon kings", "the Anglo-Saxon kings")]
    [InlineData("from 1990-", "2000 onwards", "from 1990-2000 onwards")]
    public void Join_HyphenNotFollowedByALowerCaseWord_IsKeptWithoutASpace(string text, string next, string expected)
    {
        Assert.Equal(expected, new LineJoiner([text, next]).Join(text, next));
    }

    [Fact]
    public void Join_SoftHyphen_IsAlwaysABreak()
    {
        Assert.Equal("customer", new LineJoiner([]).Join("cus\u00AD", "tomer"));
    }

    [Fact]
    public void Join_LineEndingInAWord_AddsASpace()
    {
        Assert.Equal("the end of a line", new LineJoiner([]).Join("the end", "of a line"));
    }
}
