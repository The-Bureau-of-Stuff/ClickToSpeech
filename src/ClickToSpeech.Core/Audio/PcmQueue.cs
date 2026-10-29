using System.Threading.Channels;

namespace ClickToSpeech.Core.Audio;

// Samples handed from synthesis to a player while synthesis is still going (the preview, spec §5).
// The reader waits when it has caught up, rather than taking the gap for the end.
public sealed class PcmQueue
{
    private readonly Channel<short[]> pieces =
        Channel.CreateUnbounded<short[]>(new UnboundedChannelOptions { SingleReader = true });
    private short[] current = [];
    private int offset;

    public void Append(short[] samples) => pieces.Writer.TryWrite(samples);

    public void Complete() => pieces.Writer.TryComplete();

    // Copies up to buffer.Length samples into buffer. 0 means the queue is complete and fully read.
    public async Task<int> ReadAsync(short[] buffer, CancellationToken cancellationToken)
    {
        while (offset == current.Length)
        {
            if (!await pieces.Reader.WaitToReadAsync(cancellationToken))
            {
                return 0;
            }

            if (pieces.Reader.TryRead(out short[]? next))
            {
                current = next;
                offset = 0;
            }
        }

        int count = Math.Min(buffer.Length, current.Length - offset);
        Array.Copy(current, offset, buffer, 0, count);
        offset += count;
        return count;
    }
}
