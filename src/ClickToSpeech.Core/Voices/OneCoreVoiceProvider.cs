using ClickToSpeech.Core.Audio;
using Windows.Media.SpeechSynthesis;

namespace ClickToSpeech.Core.Voices;

public sealed class OneCoreVoiceProvider : IVoiceProvider, IDisposable
{
    private readonly SpeechSynthesizer synthesizer = new();

    // The app previews, measures and converts on one synthesiser, and each call sets its voice and
    // rate first, so two calls in flight would speak with each other's settings.
    private readonly SemaphoreSlim oneCallAtATime = new(1, 1);

    public IReadOnlyList<Voice> ListVoices() =>
        SpeechSynthesizer.AllVoices.Select(ToVoice).ToList();

    // The voice chosen in Windows' own speech settings; null when no OneCore voice is installed.
    public static Voice? DefaultVoice() =>
        SpeechSynthesizer.DefaultVoice is VoiceInformation voice ? ToVoice(voice) : null;

    public async Task<MonoPcm> SynthesizeSsmlAsync(
        Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken)
    {
        await oneCallAtATime.WaitAsync(cancellationToken);
        try
        {
            synthesizer.Voice = SpeechSynthesizer.AllVoices.First(candidate => candidate.Id == voice.Id);
            synthesizer.Options.SpeakingRate = speakingRate;

            using SpeechSynthesisStream stream =
                await synthesizer.SynthesizeSsmlToStreamAsync(ssml).AsTask(cancellationToken);
            using var wav = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(wav, cancellationToken);
            return MonoPcm.FromWav(wav.ToArray());
        }
        finally
        {
            oneCallAtATime.Release();
        }
    }

    public void Dispose()
    {
        synthesizer.Dispose();
        oneCallAtATime.Dispose();
    }

    private static Voice ToVoice(VoiceInformation voice) =>
        new(VoiceEngine.OneCore, voice.Id, voice.DisplayName, voice.Language);
}
