using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using ClickToSpeech.Core.Audio;

namespace ClickToSpeech.Core.Voices;

// SAPI5 converts to whatever format it is asked for, so it is always asked for the same one: a
// third-party voice may natively produce 11 kHz, 8-bit or stereo audio, and every segment of a
// file has to share one format.
public sealed class SapiVoiceProvider : IVoiceProvider, IDisposable
{
    private const int SampleRate = 22050;

    // SAPI's integer rate runs -10..10 for a third to three times normal speed, so one step is a
    // factor of 3^(1/10). Measured: -1 lengthened a paragraph by 9%, -2 by 21%.
    private static readonly double RateStepFactor = Math.Log(3) / 10;

    private readonly SpeechSynthesizer synthesizer = new();

    // Each call selects its voice and rate on the one synthesiser before speaking, so the app's
    // preview, measuring and converting must take turns (OneCoreVoiceProvider has the same gate).
    private readonly object oneCallAtATime = new();

    public IReadOnlyList<Voice> ListVoices() =>
        synthesizer.GetInstalledVoices()
            .Where(installed => installed.Enabled)
            .Select(installed => new Voice(
                VoiceEngine.Sapi5, installed.VoiceInfo.Name, installed.VoiceInfo.Name, installed.VoiceInfo.Culture.Name))
            .ToList();

    public Task<MonoPcm> SynthesizeSsmlAsync(
        Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            lock (oneCallAtATime)
            {
                return Synthesize(voice, ssml, speakingRate);
            }
        }, cancellationToken);

    public void Dispose() => synthesizer.Dispose();

    private MonoPcm Synthesize(Voice voice, string ssml, double speakingRate)
    {
        synthesizer.SelectVoice(voice.Id);
        synthesizer.Rate = Math.Clamp((int)Math.Round(Math.Log(speakingRate) / RateStepFactor), -10, 10);

        using var pcm = new MemoryStream();
        synthesizer.SetOutputToAudioStream(
            pcm, new SpeechAudioFormatInfo(SampleRate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
        try
        {
            synthesizer.SpeakSsml(ssml);
        }
        finally
        {
            synthesizer.SetOutputToNull();
        }

        return MonoPcm.FromRawBytes(SampleRate, pcm.ToArray());
    }
}
