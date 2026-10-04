using ClickToSpeech.Core.Audio;
using Windows.Media.SpeechSynthesis;

namespace ClickToSpeech.Core.Voices;

public sealed class OneCoreVoiceProvider : IVoiceProvider, IDisposable
{
    private readonly SpeechSynthesizer synthesizer = new();

    public IReadOnlyList<Voice> ListVoices() =>
        SpeechSynthesizer.AllVoices
            .Select(voice => new Voice(VoiceEngine.OneCore, voice.Id, voice.DisplayName, voice.Language))
            .ToList();

    public async Task<MonoPcm> SynthesizeSsmlAsync(
        Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken)
    {
        synthesizer.Voice = SpeechSynthesizer.AllVoices.First(candidate => candidate.Id == voice.Id);
        synthesizer.Options.SpeakingRate = speakingRate;

        using SpeechSynthesisStream stream = await synthesizer.SynthesizeSsmlToStreamAsync(ssml).AsTask(cancellationToken);
        using var wav = new MemoryStream();
        await stream.AsStreamForRead().CopyToAsync(wav, cancellationToken);
        return MonoPcm.FromWav(wav.ToArray());
    }

    public void Dispose() => synthesizer.Dispose();
}
