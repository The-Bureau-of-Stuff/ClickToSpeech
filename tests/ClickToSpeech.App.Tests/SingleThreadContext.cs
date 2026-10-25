using System.Collections.Concurrent;

namespace ClickToSpeech.App.Tests;

// Runs an async test body on the test's own thread, as the app runs the view model on its UI thread:
// every continuation is queued back here, so none overlap. The read bookkeeping (MainViewModel's
// _reads) relies on that; xunit's own context runs continuations on several threads at once.
internal sealed class SingleThreadContext : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> queue = [];

    public static void Run(Func<Task> body)
    {
        SynchronizationContext? previous = Current;
        var context = new SingleThreadContext();
        SetSynchronizationContext(context);
        try
        {
            Task task = body();
            task.ContinueWith(_ => context.queue.CompleteAdding(), TaskScheduler.Default);
            foreach ((SendOrPostCallback callback, object? state) in context.queue.GetConsumingEnumerable())
            {
                callback(state);
            }

            task.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            queue.Add((d, state));
        }
        catch (InvalidOperationException)
        {
            // The body has finished; a read it didn't wait for has nowhere left to continue.
        }
    }
}
