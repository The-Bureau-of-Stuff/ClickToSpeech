namespace ClickToSpeech.App.Layout;

// When BlockStackLayout held the text pane still, the user is told once per document: not on
// every held round of a drag, and not for a round that the message bar's own appearance sets off.
public sealed class HeldBlocksNotice
{
    private readonly HashSet<object> _toldFor = new(ReferenceEqualityComparer.Instance);

    // Whether to tell the user about a hold while this document is shown; true only the first time.
    public bool ShouldTell(object document) => _toldFor.Add(document);
}
