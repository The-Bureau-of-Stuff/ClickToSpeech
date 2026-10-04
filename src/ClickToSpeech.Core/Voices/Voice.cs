namespace ClickToSpeech.Core.Voices;

public enum VoiceEngine
{
    OneCore,
    Sapi5,
}

// Id is the engine's own key for selecting the voice again; Name is what the user sees.
public sealed record Voice(VoiceEngine Engine, string Id, string Name, string Language);
