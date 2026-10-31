using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Synthesis;

// A voice's synthesis failed while playing, with the engine's own exception inside. Carries the voice
// because after a change while playing the one that failed need not be the one selected now.
public sealed class VoiceFailedException(Voice voice, Exception innerException)
    : Exception($"{voice.Name} couldn't speak: {innerException.Message}", innerException)
{
    public Voice Voice { get; } = voice;
}
