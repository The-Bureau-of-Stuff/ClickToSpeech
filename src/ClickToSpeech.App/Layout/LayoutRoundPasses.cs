namespace ClickToSpeech.App.Layout;

// Counts the text pane's measure passes in one layout round, the passes WinUI runs back to back
// until the window's layout settles. A round normally takes a handful. WinUI gives up at 250 and
// throws LayoutCycleException, after which nothing in the window is laid out or drawn again: no
// step the app can take brings it back (tried 2026-11-13: scrolling, a new layout and items, an
// empty pane, the window's content put back, a resize, a second window on the same thread, and one
// on another thread, which WinUI refuses). So past Limit the layout stops moving blocks until the
// round ends, which lets the round settle well before WinUI's 250.
public sealed class LayoutRoundPasses
{
    public const int Limit = 50;

    private int _passes;

    public bool IsFirstOfRound => _passes == 1;

    // The first pass held still in a round, so it is reported once.
    public bool IsOneOverLimit => _passes == Limit + 1;

    // Counts this pass, and says whether it may still move blocks.
    public bool Count()
    {
        _passes++;
        return _passes <= Limit;
    }

    public void EndRound() => _passes = 0;
}
