using System.Runtime.InteropServices.WindowsRuntime;
using ClickToSpeech.App.Diagnostics;
using ClickToSpeech.Core.Synthesis;
using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;

namespace ClickToSpeech.App.Playback;

// A MediaPlayer fed from a PlaybackStream through a MediaStreamSource, which has one format, so each
// stream (a new one at a change of engine) gets a source of its own.
public sealed class MediaPlaybackPlayer : IPlaybackPlayer
{
    // How often PositionChanged is raised: for the word highlight. At 1.8x a short word lasts about
    // 100 ms, which 200 ms ticks could skip entirely; 50 ms lights every word and lags at most 50 ms.
    // Each tick is a position read and two lookups, and the pane redraws only when the word changes.
    private static readonly TimeSpan PositionInterval = TimeSpan.FromMilliseconds(50);

    private readonly DispatcherQueue _dispatcherQueue;
    private readonly MediaPlayer _player = new();
    private readonly DispatcherQueueTimer _positionTimer;
    private int _sampleRate;

    // Moved on by every Play and Stop, so an end that arrives after either is not reported.
    private int _generation;

    public MediaPlaybackPlayer(DispatcherQueue dispatcherQueue)
    {
        _dispatcherQueue = dispatcherQueue;

        // Keeps the app out of Windows' media controls and away from media keys: Speech has its own
        // controls, and the panel's buttons would drive the player behind MainViewModel's back.
        _player.CommandManager.IsEnabled = false;
        _player.MediaEnded += OnMediaEnded;
        _positionTimer = dispatcherQueue.CreateTimer();
        _positionTimer.Interval = PositionInterval;
        _positionTimer.Tick += (_, _) => PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? StreamEnded;

    public event EventHandler? PositionChanged;

    // The session's position follows the samples' timestamps, which start at 0 in each stream.
    public long SamplePosition => (long)(_player.PlaybackSession.Position.TotalSeconds * _sampleRate);

    public void Play(PlaybackStream stream, CancellationToken cancellationToken)
    {
        _sampleRate = stream.SampleRate;
        Interlocked.Increment(ref _generation);
        _player.Source = MediaSource.CreateFromMediaStreamSource(CreateStreamSource(stream, cancellationToken));
        _player.Play();
        _positionTimer.Start();
    }

    public void Pause()
    {
        _player.Pause();
        _positionTimer.Stop();
    }

    public void Resume()
    {
        _player.Play();
        _positionTimer.Start();
    }

    public void Stop()
    {
        _player.Pause();
        Interlocked.Increment(ref _generation);
        _player.Source = null;
        _positionTimer.Stop();
    }

    // MediaPlayer holds a native resource the GC doesn't free promptly (ClickToSlideshow's
    // ReleasePreviewPlayer).
    public void Dispose()
    {
        _positionTimer.Stop();
        _player.MediaEnded -= OnMediaEnded;
        _player.Dispose();
    }

    // Fires on a WinRT thread, not the UI thread, so a Stop or a new Play can come before it is handled.
    private void OnMediaEnded(MediaPlayer sender, object args)
    {
        int ended = Volatile.Read(ref _generation);
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (ended == _generation)
            {
                _positionTimer.Stop();
                StreamEnded?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    // Hands the stream's samples to the player as they arrive, a tenth of a second at a time. If the
    // player catches up with synthesis, the request waits for more instead of ending the stream.
    private static MediaStreamSource CreateStreamSource(PlaybackStream stream, CancellationToken cancellationToken)
    {
        var format = AudioEncodingProperties.CreatePcm((uint)stream.SampleRate, 1, 16);
        var source = new MediaStreamSource(new AudioStreamDescriptor(format))
        {
            CanSeek = false,
            BufferTime = TimeSpan.Zero,
        };
        var buffer = new short[stream.SampleRate / 10];
        TimeSpan position = TimeSpan.Zero;
        source.SampleRequested += async (_, args) =>
        {
            MediaStreamSourceSampleRequestDeferral deferral = args.Request.GetDeferral();
            try
            {
                try
                {
                    int count = await stream.ReadAsync(buffer, cancellationToken);
                    if (count > 0)
                    {
                        var bytes = new byte[count * sizeof(short)];
                        Buffer.BlockCopy(buffer, 0, bytes, 0, bytes.Length);
                        TimeSpan duration = TimeSpan.FromSeconds(count / (double)stream.SampleRate);
                        MediaStreamSample sample = MediaStreamSample.CreateFromBuffer(bytes.AsBuffer(), position);
                        sample.Duration = duration;
                        args.Request.Sample = sample;
                        position += duration;
                    }

                    // With no sample the stream ends, and the player raises MediaEnded.
                }
                catch (OperationCanceledException)
                {
                    // Stopped: end the stream.
                }
                finally
                {
                    deferral.Complete();
                }
            }
            catch (Exception ex)
            {
                // An exception escaping this async void handler would end the process unlogged. The
                // likely one: closing disposes the player right after cancelling, so the source can be
                // closed by the time the read returns. Any failure before Complete still ends the stream.
                AppLog.LogError("PlaybackStream", ex);
            }
        };
        return source;
    }
}
