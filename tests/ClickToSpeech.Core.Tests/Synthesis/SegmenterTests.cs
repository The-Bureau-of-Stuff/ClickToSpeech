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
}
