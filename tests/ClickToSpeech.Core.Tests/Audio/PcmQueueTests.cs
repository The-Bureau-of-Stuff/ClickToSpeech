using ClickToSpeech.Core.Audio;

namespace ClickToSpeech.Core.Tests.Audio;

public class PcmQueueTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task ReadAsync_CrossesPiecesInOrderAndReturnsZeroOnceCompleteAndRead()
    {
        var queue = new PcmQueue();
        queue.Append([1, 2, 3]);
        queue.Append([4, 5]);
        queue.Complete();
        short[] buffer = new short[2];

        var read = new List<short>();
        int count;
        while ((count = await queue.ReadAsync(buffer, CancellationToken.None).WaitAsync(Timeout)) > 0)
        {
            read.AddRange(buffer.Take(count));
        }

        Assert.Equal([1, 2, 3, 4, 5], read);
    }

    // A player that catches up with synthesis must wait for more, not take the gap for the end.
    [Fact]
    public async Task ReadAsync_CaughtUpWhileOpen_WaitsForTheNextPiece()
    {
        var queue = new PcmQueue();
        queue.Append([1]);
        short[] buffer = new short[4];
        Assert.Equal(1, await queue.ReadAsync(buffer, CancellationToken.None));

        Task<int> waiting = queue.ReadAsync(buffer, CancellationToken.None);
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);

        queue.Append([7, 8]);
        Assert.Equal(2, await waiting.WaitAsync(Timeout));
        Assert.Equal(7, buffer[0]);
        Assert.Equal(8, buffer[1]);
    }

    [Fact]
    public async Task ReadAsync_CancelledWhileWaiting_Throws()
    {
        var queue = new PcmQueue();
        using var cancellation = new CancellationTokenSource();
        Task<int> waiting = queue.ReadAsync(new short[4], cancellation.Token);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Timeout));
    }
}
