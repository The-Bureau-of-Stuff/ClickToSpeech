using ClickToSpeech.Core.Synthesis;

namespace ClickToSpeech.App.Playback;

// Where read aloud is heard: MediaPlaybackPlayer in the app, a fake in the view model's tests, which
// can't open the speakers. One stream at a time; Play replaces the one before. Events are raised on
// the UI thread.
public interface IPlaybackPlayer : IDisposable
{
    // The stream playing has been heard to its end: its ReadAsync returned 0.
    event EventHandler? StreamEnded;

    // Often enough to follow word by word while playing; not while paused.
    event EventHandler? PositionChanged;

    // How far into the stream playing the listener is, in that stream's samples.
    long SamplePosition { get; }

    void Play(PlaybackStream stream, CancellationToken cancellationToken);

    void Pause();

    void Resume();

    void Stop();
}
