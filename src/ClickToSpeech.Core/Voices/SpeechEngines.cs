namespace ClickToSpeech.Core.Voices;

// Both engines, so a voice from the merged list can be sent to the one that owns it.
public sealed class SpeechEngines : IDisposable
{
    private readonly OneCoreVoiceProvider oneCore = new();
    private readonly SapiVoiceProvider sapi = new();

    public IReadOnlyList<Voice> ListVoices() => VoiceList.Merge(oneCore.ListVoices(), sapi.ListVoices());

    public IVoiceProvider ProviderFor(Voice voice) => voice.Engine == VoiceEngine.OneCore ? oneCore : sapi;

    public void Dispose()
    {
        oneCore.Dispose();
        sapi.Dispose();
    }
}
