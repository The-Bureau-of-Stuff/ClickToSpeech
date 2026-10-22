namespace ClickToSpeech.App.ViewModels;

// What a save wrote. Failure is null when every file was written, and an
// OperationCanceledException when the user stopped it. Files written before a stop or a failure
// are complete, so they stay.
public sealed record SaveResult(IReadOnlyList<string> SavedPaths, int FileCount, Exception? Failure)
{
    public bool WasCancelled => Failure is OperationCanceledException;
}
