using System.Collections.Specialized;
using ClickToSpeech.App.Diagnostics;
using ClickToSpeech.Core.Documents;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ClickToSpeech.App.Layout;

// The preview pane's blocks, one under another, realised only around the view. In place of
// StackLayout, whose estimates never settled on a long book (BlockOffsets says why).
public sealed partial class BlockStackLayout : VirtualizingLayout
{
    private readonly LayoutRoundPasses _roundPasses = new();

    // Raised after a round in which blocks were held still, once that round has settled.
    public event EventHandler? BlocksHeld;

    protected override void InitializeForContextCore(VirtualizingLayoutContext context) =>
        context.LayoutState = new State();

    protected override void UninitializeForContextCore(VirtualizingLayoutContext context) =>
        context.LayoutState = null;

    // Another document's blocks: the repeater clears the old elements itself.
    protected override void OnItemsChangedCore(
        VirtualizingLayoutContext context, object source, NotifyCollectionChangedEventArgs args)
    {
        var state = (State)context.LayoutState;
        state.Offsets = null;
        state.Realized.Clear();
        InvalidateMeasure();
    }

    // The width is finite: the pane scrolls only vertically.
    protected override Size MeasureOverride(VirtualizingLayoutContext context, Size availableSize)
    {
        var state = (State)context.LayoutState;
        double width = availableSize.Width;
        bool blocksMayMove = CountPass();

        // A new width wraps every block differently, so the heights measured at the old one go; not
        // in a pass held still, as a width that keeps changing can be the cycle itself.
        if (state.Offsets is null || state.Offsets.Count != context.ItemCount
            || (blocksMayMove && Math.Abs(state.Width - width) > 0.5))
        {
            state.Offsets = new BlockOffsets(EstimateHeights(context, width));
            state.Width = width;
        }

        BlockOffsets offsets = state.Offsets;
        var realized = new List<int>();
        if (offsets.Count > 0)
        {
            Rect window = context.RealizationRect;
            int first = offsets.IndexAt(window.Y);
            RecycleOutside(context, state.Realized, first, int.MaxValue);
            double top = offsets.TopOf(first);
            for (int index = first; index < offsets.Count && top < window.Y + window.Height; index++)
            {
                double height = MeasureBlock(context, index, width);
                if (blocksMayMove)
                {
                    offsets.SetMeasured(index, height);
                }

                top += offsets.HeightOf(index);
                realized.Add(index);
            }

            RecycleOutside(context, state.Realized, first, realized.Count > 0 ? realized[^1] : first - 1);

            // A block asked for by index (the heard one, brought into view) may lie outside the view.
            int anchor = context.RecommendedAnchorIndex;
            if (anchor >= 0 && anchor < offsets.Count && !realized.Contains(anchor))
            {
                double height = MeasureBlock(context, anchor, width);
                if (blocksMayMove)
                {
                    offsets.SetMeasured(anchor, height);
                }

                realized.Add(anchor);
            }
        }

        state.Realized = realized;
        return new Size(width, offsets.Extent);
    }

    protected override Size ArrangeOverride(VirtualizingLayoutContext context, Size finalSize)
    {
        var state = (State)context.LayoutState;
        if (state.Offsets is BlockOffsets offsets)
        {
            foreach (int index in state.Realized)
            {
                context.GetOrCreateElementAt(index).Arrange(
                    new Rect(0, offsets.TopOf(index), finalSize.Width, offsets.HeightOf(index)));
            }
        }

        return finalSize;
    }

    // A pass past LayoutRoundPasses.Limit leaves every block where it is, so the round can settle. The
    // count starts again once the round is over: the queued calls run only when layout lets go of
    // the UI thread, EndRound first, as it was queued first.
    private bool CountPass()
    {
        bool blocksMayMove = _roundPasses.Count();
        if (_roundPasses.IsFirstOfRound)
        {
            DispatcherQueue.GetForCurrentThread().TryEnqueue(DispatcherQueuePriority.Low, _roundPasses.EndRound);
        }

        if (!blocksMayMove && _roundPasses.IsOneOverLimit)
        {
            AppLog.LogWarning("BlockStackLayout", $"{LayoutRoundPasses.Limit} passes in one layout round: blocks held still");

            // Queued like EndRound, so whatever it shows doesn't change layout inside this round.
            DispatcherQueue.GetForCurrentThread().TryEnqueue(
                DispatcherQueuePriority.Low, () => BlocksHeld?.Invoke(this, EventArgs.Empty));
        }

        return blocksMayMove;
    }

    private static double MeasureBlock(VirtualizingLayoutContext context, int index, double width)
    {
        UIElement element = context.GetOrCreateElementAt(index);
        element.Measure(new Size(width, double.PositiveInfinity));
        return element.DesiredSize.Height;
    }

    // Blocks realised last pass that this one leaves out, recycled before the new ones are made so
    // their elements can be reused.
    private static void RecycleOutside(VirtualizingLayoutContext context, List<int> previous, int first, int last)
    {
        for (int i = previous.Count - 1; i >= 0; i--)
        {
            int index = previous[i];
            if ((index < first || index > last) && index < context.ItemCount)
            {
                context.RecycleElement(context.GetOrCreateElementAt(index));
                previous.RemoveAt(i);
            }
        }
    }

    // Lines from the length of the text, at the templates' sizes in MainWindow.xaml (Segoe UI 14 on a
    // 22 line height, the heading's 20 on 28, padding and margin). Only where a block sits before it
    // is measured: a poor guess moves the thumb a little, never the text in view.
    private static double[] EstimateHeights(VirtualizingLayoutContext context, double width)
    {
        var heights = new double[context.ItemCount];
        for (int index = 0; index < heights.Length; index++)
        {
            var block = (DocumentBlock)context.GetItemAt(index);
            bool heading = block.Kind == BlockKind.Heading;
            double characterWidth = heading ? 10 : 7;
            double lineHeight = heading ? 28 : 22;
            double padding = heading ? 16 : 12;
            double textWidth = Math.Max(width - 16, characterWidth);
            heights[index] = Math.Max(1, Math.Ceiling(block.Text.Length * characterWidth / textWidth)) * lineHeight + padding;
        }

        return heights;
    }

    // Kept between passes: where the blocks sit, the width they were measured at, and which are realised.
    private sealed class State
    {
        public BlockOffsets? Offsets { get; set; }

        public double Width { get; set; }

        public List<int> Realized { get; set; } = [];
    }
}
