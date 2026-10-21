using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.App.State;

// How a voice is remembered between sessions. The engine is part of it because an Id is only
// unique within its engine.
public static class VoiceKeys
{
    public static string For(Voice voice) => $"{voice.Engine}:{voice.Id}";
}
