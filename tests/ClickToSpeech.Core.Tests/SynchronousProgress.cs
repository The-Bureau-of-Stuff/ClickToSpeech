namespace ClickToSpeech.Core.Tests;

// Progress<T> posts to the thread pool, so its reports could arrive after the call under test
// returns; this one records each report as it is made.
internal sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
