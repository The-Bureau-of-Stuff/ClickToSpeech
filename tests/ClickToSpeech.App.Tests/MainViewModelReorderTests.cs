using ClickToSpeech.App.State;
using ClickToSpeech.App.ViewModels;

namespace ClickToSpeech.App.Tests;

// Ported from ClickToSlideshow: MoveSelected/RemoveSelected's index arithmetic (multi-select
// iteration order, undo reinsertion at the original index) is easy to get subtly wrong, and is
// reachable without a DispatcherQueue or speech engines, which only the estimate and preview use.
public class MainViewModelReorderTests
{
    private static MainViewModel CreateViewModelWithDocuments(params string[] paths)
    {
        var viewModel = new MainViewModel(null!, null!);
        foreach (string path in paths)
        {
            viewModel.Documents.Add(new DocumentItem(path));
        }

        return viewModel;
    }

    private static List<string> SourcePaths(MainViewModel viewModel) =>
        viewModel.Documents.Select(item => item.SourcePath).ToList();

    [Fact]
    public void MoveSelected_SingleItemDown_MovesOnePlaceDown()
    {
        MainViewModel viewModel = CreateViewModelWithDocuments("a", "b", "c");

        viewModel.MoveSelected([viewModel.Documents[1]], delta: 1);

        Assert.Equal(["a", "c", "b"], SourcePaths(viewModel));
    }

    [Fact]
    public void MoveSelected_ItemAlreadyAtBoundary_LeavesOrderUnchanged()
    {
        MainViewModel viewModel = CreateViewModelWithDocuments("a", "b", "c");

        viewModel.MoveSelected([viewModel.Documents[2]], delta: 1);

        Assert.Equal(["a", "b", "c"], SourcePaths(viewModel));
    }

    // Moving two selected documents down must keep their relative order, which needs the
    // selection walked from the bottom when shifting down.
    [Fact]
    public void MoveSelected_TwoAdjacentItemsDown_PreservesRelativeOrder()
    {
        MainViewModel viewModel = CreateViewModelWithDocuments("a", "b", "c");

        viewModel.MoveSelected([viewModel.Documents[0], viewModel.Documents[1]], delta: 1);

        Assert.Equal(["c", "a", "b"], SourcePaths(viewModel));
    }

    [Fact]
    public void MoveSelected_ThenUndo_RestoresOriginalOrder()
    {
        MainViewModel viewModel = CreateViewModelWithDocuments("a", "b", "c");
        viewModel.MoveSelected([viewModel.Documents[1]], delta: 1);

        viewModel.Undo();

        Assert.Equal(["a", "b", "c"], SourcePaths(viewModel));
    }

    [Fact]
    public void RemoveSelected_MultipleNonAdjacent_ThenUndo_ReinsertsAtOriginalIndices()
    {
        MainViewModel viewModel = CreateViewModelWithDocuments("a", "b", "c");
        viewModel.RemoveSelected([viewModel.Documents[0], viewModel.Documents[2]]);
        Assert.Equal(["b"], SourcePaths(viewModel));

        viewModel.Undo();

        Assert.Equal(["a", "b", "c"], SourcePaths(viewModel));
    }

    // The list's own drag-reorder changes Documents directly; only the collection handler can
    // record its undo.
    [Fact]
    public void DragReorder_ThenUndo_RestoresOriginalOrder()
    {
        MainViewModel viewModel = CreateViewModelWithDocuments("a", "b", "c");
        viewModel.Documents.Move(0, 2);

        viewModel.Undo();

        Assert.Equal(["a", "b", "c"], SourcePaths(viewModel));
    }

    // The other form a drag can take, as UWP's ListView did it: a Remove, then an Add of the same
    // document. Without pairing the two, the drag leaves nothing to undo.
    [Fact]
    public void DragReorderAsRemoveThenAdd_ThenUndo_RestoresOriginalOrder()
    {
        MainViewModel viewModel = CreateViewModelWithDocuments("a", "b", "c");
        DocumentItem a = viewModel.Documents[0];
        viewModel.Documents.RemoveAt(0);
        viewModel.Documents.Insert(2, a);
        Assert.Equal(["b", "c", "a"], SourcePaths(viewModel));

        viewModel.Undo();

        Assert.Equal(["a", "b", "c"], SourcePaths(viewModel));
    }

    [Fact]
    public void ApplySortByName_OrdersNaturallyAndUndoesInOneStep()
    {
        MainViewModel viewModel = CreateViewModelWithDocuments("Chapter 10.docx", "Chapter 2.docx", "Chapter 1.docx");

        viewModel.ApplySort(SortOrder.NameNatural);
        Assert.Equal(["Chapter 1.docx", "Chapter 2.docx", "Chapter 10.docx"], SourcePaths(viewModel));

        viewModel.Undo();
        Assert.Equal(["Chapter 10.docx", "Chapter 2.docx", "Chapter 1.docx"], SourcePaths(viewModel));
    }

    [Fact]
    public void ReverseOrder_ThenUndo_RestoresOriginalOrder()
    {
        MainViewModel viewModel = CreateViewModelWithDocuments("a", "b", "c");

        viewModel.ReverseOrder();
        Assert.Equal(["c", "b", "a"], SourcePaths(viewModel));

        viewModel.Undo();
        Assert.Equal(["a", "b", "c"], SourcePaths(viewModel));
    }
}
