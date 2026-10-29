using ClickToSpeech.Core.Audio;

namespace ClickToSpeech.Core.Voices;

// A word the voice spoke: Sample is where it starts, counted from the start of the clip or, further
// down the pipeline, of whatever now holds the clip; TextStart and TextLength are the characters it
// reads. A word ends where the next begins: OneCore reports no duration, and SAPI's isn't used.
public readonly record struct WordTiming(int Sample, int TextStart, int TextLength)
{
    public WordTiming Shifted(int samples, int characters) => new(Sample + samples, TextStart + characters, TextLength);
}

// Words is in time order, positioned in the SSML's text (SsmlText); empty for a voice that reports
// no word boundaries. Saving uses Audio alone.
public sealed record SpokenClip(MonoPcm Audio, IReadOnlyList<WordTiming> Words);
