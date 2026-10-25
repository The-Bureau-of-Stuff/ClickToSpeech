using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;

namespace ClickToSpeech.Core.Tests.Synthesis;

public class SegmenterTests
{
    [Fact]
    public void Split_ParagraphOverTheLimit_IsCutOnlyBetweenSentences()
    {
        const string text = "First sentence here. Second one, “quoted.” Third sentence! Fourth?";

        IReadOnlyList<SpeechSegment> segments = Segmenter.Split([new DocumentBlock(BlockKind.Paragraph, text)], maxCharacters: 45);

        Assert.Equal(
            [
                new SpeechSegment(BlockKind.Paragraph, "First sentence here. Second one, “quoted.”"),
                new SpeechSegment(BlockKind.Paragraph, "Third sentence! Fourth?", ContinuesParagraph: true),
            ],
            segments);
    }

    [Fact]
    public void Split_SingleSentenceOverTheLimit_StaysWhole()
    {
        const string text = "One long sentence that runs past the limit without stopping";

        SpeechSegment segment = Assert.Single(Segmenter.Split([new DocumentBlock(BlockKind.Paragraph, text)], maxCharacters: 10));

        Assert.Equal(text, segment.Text);
    }

    [Fact]
    public void Split_EachBlockIsItsOwnSegment()
    {
        IReadOnlyList<SpeechSegment> segments = Segmenter.Split(
            [new DocumentBlock(BlockKind.Heading, "Title"), new DocumentBlock(BlockKind.Paragraph, "Body.")]);

        Assert.Equal(
            [new SpeechSegment(BlockKind.Heading, "Title"), new SpeechSegment(BlockKind.Paragraph, "Body.")],
            segments);
    }

    [Fact]
    public void CountSentences_CountsClosingPunctuationFollowedBySpace()
    {
        Assert.Equal(3, Segmenter.CountSentences("It works. Does it? “Yes,” she said! "));
    }

    // Each piece becomes an SSML sentence, overriding the voice, so a full stop that seldom ends a
    // sentence must not split: there the voice keeps judging, as it did before sentences were marked.
    [Theory]
    [InlineData("We met John F. Kennedy there.")]
    [InlineData("The U.S. Army arrived.")]
    [InlineData("Use a tool, e.g. Word, for that.")]
    [InlineData("Ask Dr. Smith about it.")]
    [InlineData("See No. 5 on the list.")]
    [InlineData("Apples, pears etc. are fine.")]
    [InlineData("Version 3.5 is out.")]
    public void SplitSentences_AbbreviationsAndInitials_StayInOneSentence(string text)
    {
        Assert.Equal([text], Segmenter.SplitSentences(text));
    }

    [Fact]
    public void SplitSentences_ACapitalEndingALongerWord_EndsTheSentence()
    {
        Assert.Equal(
            ["You can use GPUs in Hyper-V.", "Hyper-V offers two ways."],
            Segmenter.SplitSentences("You can use GPUs in Hyper-V. Hyper-V offers two ways."));
    }
}
