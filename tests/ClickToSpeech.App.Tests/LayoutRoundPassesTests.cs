using ClickToSpeech.App.Layout;

namespace ClickToSpeech.App.Tests;

public class LayoutRoundPassesTests
{
    // WinUI gives up at 250 passes and the window never lays out again, so the layout has to stop
    // moving blocks well before that.
    [Fact]
    public void Count_PastTheLimit_HoldsBlocksStill_WellBeforeWinUIGivesUp()
    {
        var passes = new LayoutRoundPasses();

        for (int pass = 1; pass <= LayoutRoundPasses.Limit; pass++)
        {
            Assert.True(passes.Count());
        }

        Assert.False(passes.Count());
        Assert.True(LayoutRoundPasses.Limit <= 100);
    }

    [Fact]
    public void Count_KeepsHoldingStill_ForTheRestOfTheRound()
    {
        var passes = new LayoutRoundPasses();
        for (int pass = 0; pass <= LayoutRoundPasses.Limit; pass++)
        {
            passes.Count();
        }

        for (int pass = 0; pass < 200; pass++)
        {
            Assert.False(passes.Count());
        }
    }

    // A held round must not hold the next one: blocks would never be measured again.
    [Fact]
    public void EndRound_LetsTheNextRoundMoveBlocks()
    {
        var passes = new LayoutRoundPasses();
        for (int pass = 0; pass <= LayoutRoundPasses.Limit; pass++)
        {
            passes.Count();
        }

        passes.EndRound();

        Assert.True(passes.Count());
        Assert.True(passes.IsFirstOfRound);
    }

    // The round's end is queued once, on its first pass; the hold is reported once, on its first held pass.
    [Fact]
    public void FirstOfRound_AndOneOverLimit_AreTrueOnlyOnce()
    {
        var passes = new LayoutRoundPasses();
        int firsts = 0;
        int overs = 0;

        for (int pass = 0; pass < LayoutRoundPasses.Limit * 3; pass++)
        {
            passes.Count();
            firsts += passes.IsFirstOfRound ? 1 : 0;
            overs += passes.IsOneOverLimit ? 1 : 0;
        }

        Assert.Equal(1, firsts);
        Assert.Equal(1, overs);
    }
}
