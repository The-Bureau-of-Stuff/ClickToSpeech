namespace ClickToSpeech.App.Layout;

// Where each block of the preview sits: its estimated height until it has been measured, then its
// measured one, kept. A block's top is the sum of the heights above it, so measuring a block moves
// only the blocks below it, and the block the pane is showing stays put while it is measured.
// StackLayout instead re-estimated every unmeasured block from the average of the ones measured so
// far: the scroll bar's thumb dragged into a 29,000-block book moved them all on every pass, and
// layout gave up with a LayoutCycleException that left the window frozen (Gavin 2026-11-13).
public sealed class BlockOffsets
{
    private readonly double[] _heights;
    private readonly double[] _tops;
    private bool _topsStale = true;

    public BlockOffsets(double[] estimatedHeights)
    {
        _heights = estimatedHeights;
        _tops = new double[estimatedHeights.Length + 1];
    }

    public int Count => _heights.Length;

    public double Extent => Tops[Count];

    public double HeightOf(int index) => _heights[index];

    public double TopOf(int index) => Tops[index];

    public void SetMeasured(int index, double height)
    {
        if (_heights[index] != height)
        {
            _heights[index] = height;
            _topsStale = true;
        }
    }

    // The block that spans this distance from the top, and the last one for anything past the end.
    public int IndexAt(double offset)
    {
        double[] tops = Tops;
        int low = 0;
        int high = Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (tops[middle] <= offset)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    // Summed again only after a height changed: a pass measures a screenful of blocks, then asks for
    // tops, so this is one sweep of the book per pass at most.
    private double[] Tops
    {
        get
        {
            if (_topsStale)
            {
                for (int index = 0; index < _heights.Length; index++)
                {
                    _tops[index + 1] = _tops[index] + _heights[index];
                }

                _topsStale = false;
            }

            return _tops;
        }
    }
}
