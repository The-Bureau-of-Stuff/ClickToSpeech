using ClickToSpeech.Core.Audio;

namespace ClickToSpeech.Core.Voices;

// Spec §4.3: each engine sees only its own voices, so there is one provider per engine.
public interface IVoiceProvider
{
    IReadOnlyList<Voice> ListVoices();

    // speakingRate is a multiple of the voice's normal speed: 1 is normal, 0.9 ten percent slower.
    Task<MonoPcm> SynthesizeSsmlAsync(Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken);
}
