using ClickToSpeech.App.Layout;

namespace ClickToSpeech.App.Tests;

public class BlockOffsetsTests
{
    [Fact]
    public void TopOf_SumsTheHeightsAbove()
    {
        var offsets = new BlockOffsets([10, 20, 30]);

        Assert.Equal(0, offsets.TopOf(0));
        Assert.Equal(30, offsets.TopOf(2));
        Assert.Equal(60, offsets.Extent);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(29.9, 1)]
    [InlineData(30, 2)]
    [InlineData(5000, 2)]
    public void IndexAt_IsTheBlockSpanningTheOffset(double offset, int expected)
    {
        var offsets = new BlockOffsets([10, 20, 30]);

        Assert.Equal(expected, offsets.IndexAt(offset));
    }

    // The drag froze the window because measuring the blocks in view moved every unmeasured block,
    // and with them the view's own place in the book. Measuring one moves only the blocks below it.
    [Fact]
    public void SetMeasured_MovesOnlyTheBlocksBelow()
    {
        var offsets = new BlockOffsets([10, 20, 30, 40]);

        offsets.SetMeasured(2, 100);

        Assert.Equal(30, offsets.TopOf(2));
        Assert.Equal(2, offsets.IndexAt(35));
        Assert.Equal(130, offsets.TopOf(3));
        Assert.Equal(170, offsets.Extent);
    }

    [Fact]
    public void SetMeasured_KeepsTheHeight_ForLaterPasses()
    {
        var offsets = new BlockOffsets([10, 20, 30]);

        offsets.SetMeasured(0, 50);
        offsets.SetMeasured(1, 20);

        Assert.Equal(50, offsets.HeightOf(0));
        Assert.Equal(50, offsets.TopOf(1));
        Assert.Equal(100, offsets.Extent);
    }
}
