using ClickToSpeech.App.ViewModels;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.App.Tests;

// When Save may start, and when closing asks first. The voice is chosen before any document has
// text, so choosing it times nothing and the null engines are never reached.
public class MainViewModelSaveStateTests
{
    private static readonly IReadOnlyList<DocumentBlock> SomeText = [new(BlockKind.Paragraph, "Some text.")];

    private static MainViewModel CreateViewModelWithVoice() =>
        new(null!, null!)
        {
            SelectedVoice = new VoiceOption(new Voice(VoiceEngine.OneCore, "id", "Zira", "en-US")),
        };

    // A document still being read could turn out to be the only one with text, or an error row,
    // so a save started now would convert a list the user hasn't seen.
    [Fact]
    public void CanSave_ADocumentStillBeingRead_IsFalseUntilItsTextArrives()
    {
        MainViewModel viewModel = CreateViewModelWithVoice();
        var ready = new DocumentItem("ready.txt");
        var reading = new DocumentItem("reading.txt");
        ready.ApplyText(SomeText);
        viewModel.Documents.Add(ready);
        viewModel.Documents.Add(reading);

        Assert.False(viewModel.CanSave);

        reading.ApplyText(SomeText);

        Assert.True(viewModel.CanSave);
    }

    [Fact]
    public void CanSave_OnlyErrorRows_IsFalse()
    {
        MainViewModel viewModel = CreateViewModelWithVoice();
        var unreadable = new DocumentItem("broken.pdf");
        unreadable.ApplyError("damaged");
        viewModel.Documents.Add(unreadable);

        Assert.False(viewModel.CanSave);
    }

    [Fact]
    public void CanSave_NoVoice_IsFalse()
    {
        var viewModel = new MainViewModel(null!, null!);
        var document = new DocumentItem("a.txt");
        document.ApplyText(SomeText);
        viewModel.Documents.Add(document);

        Assert.False(viewModel.CanSave);
    }

    // Nothing in the list could become audio, so there is nothing to lose by closing.
    [Fact]
    public void HasUnsavedChanges_OnlyErrorRows_IsFalse()
    {
        MainViewModel viewModel = CreateViewModelWithVoice();
        var unreadable = new DocumentItem("broken.pdf");
        unreadable.ApplyError("damaged");
        viewModel.Documents.Add(unreadable);

        Assert.False(viewModel.HasUnsavedChanges);
    }

    [Fact]
    public void HasUnsavedChanges_ADocumentWithText_IsTrue()
    {
        MainViewModel viewModel = CreateViewModelWithVoice();
        var document = new DocumentItem("a.txt");
        document.ApplyText(SomeText);
        viewModel.Documents.Add(document);

        Assert.True(viewModel.HasUnsavedChanges);
    }

    // The text pane keeps its last values when nothing is shown, so removing the document shown left
    // its text (or "Recognising text: 15 of 40") on screen beside a list without it.
    [Fact]
    public void RemoveSelected_TheDocumentShown_ShowsAnother()
    {
        MainViewModel viewModel = CreateViewModelWithVoice();
        var first = new DocumentItem("first.txt");
        var second = new DocumentItem("second.txt");
        first.ApplyText(SomeText);
        second.ApplyText(SomeText);
        viewModel.Documents.Add(first);
        viewModel.Documents.Add(second);
        viewModel.SelectedDocument = first;

        viewModel.RemoveSelected([first]);

        Assert.Same(second, viewModel.SelectedDocument);
    }

    [Fact]
    public void Undo_RemovalOfTheOnlyDocument_ShowsItAgain()
    {
        MainViewModel viewModel = CreateViewModelWithVoice();
        var only = new DocumentItem("only.txt");
        only.ApplyText(SomeText);
        viewModel.Documents.Add(only);
        viewModel.RemoveSelected([only]);

        viewModel.Undo();

        Assert.Same(only, viewModel.SelectedDocument);
    }

    // The list may drag a document as a Remove then an Add of the same document. Between the two it
    // is briefly not listed; the text pane must not jump to another document meanwhile.
    [Fact]
    public void DragOfTheDocumentShown_AsRemoveThenAdd_KeepsItShown()
    {
        MainViewModel viewModel = CreateViewModelWithVoice();
        var first = new DocumentItem("first.txt");
        var second = new DocumentItem("second.txt");
        first.ApplyText(SomeText);
        second.ApplyText(SomeText);
        viewModel.Documents.Add(first);
        viewModel.Documents.Add(second);
        viewModel.SelectedDocument = second;

        viewModel.Documents.Remove(second);
        viewModel.Documents.Insert(0, second);

        Assert.Same(second, viewModel.SelectedDocument);
    }
}
