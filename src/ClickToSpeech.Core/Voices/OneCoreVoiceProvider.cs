using ClickToSpeech.Core.Audio;
using Windows.Media.Core;
using Windows.Media.SpeechSynthesis;

namespace ClickToSpeech.Core.Voices;

public sealed class OneCoreVoiceProvider : IVoiceProvider, IDisposable
{
    // Word boundaries ride along as stream metadata and leave the audio as it was.
    private readonly SpeechSynthesizer synthesizer = new() { Options = { IncludeWordBoundaryMetadata = true } };

    // The app previews, measures and converts on one synthesiser, and each call sets its voice and
    // rate first, so two calls in flight would speak with each other's settings.
    private readonly SemaphoreSlim oneCallAtATime = new(1, 1);

    public IReadOnlyList<Voice> ListVoices() =>
        SpeechSynthesizer.AllVoices.Select(ToVoice).ToList();

    // The voice chosen in Windows' own speech settings; null when no OneCore voice is installed.
    public static Voice? DefaultVoice() =>
        SpeechSynthesizer.DefaultVoice is VoiceInformation voice ? ToVoice(voice) : null;

    public async Task<SpokenClip> SynthesizeSsmlAsync(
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
            MonoPcm audio = MonoPcm.FromWav(wav.ToArray());
            return new SpokenClip(
                audio, PositionsCanBeMapped(ssml) ? WordsOf(stream, new SsmlText(ssml), audio.SampleRate) : []);
        }
        finally
        {
            oneCallAtATime.Release();
        }
    }

    // After an emoji or other character outside the BMP, OneCore's positions run one short (TextRange),
    // but an entity after such a character throws them out by varying amounts: -2, +2, -9 and -10
    // characters within one sentence (spike, `--probe`). A clip like that reports no words, so its
    // paragraph is highlighted alone rather than with the wrong word lit.
    public static bool PositionsCanBeMapped(string ssml)
    {
        int outsideBmp = Array.FindIndex(ssml.ToCharArray(), char.IsHighSurrogate);
        return outsideBmp < 0 || ssml.IndexOf('&', outsideBmp) < 0;
    }

    // A word cue's characters in the SSML's text, from the first and last (inclusive) SSML indexes it
    // reports, or null when it covers no text. From around an emoji or other character outside the BMP
    // (its own sentence, or the next when an entity comes before it), OneCore reports positions one
    // short (spike), which puts a word's start on the space or the markup before it. No word starts
    // there, so both ends move on to the first spoken character after it.
    public static (int Start, int Length)? TextRange(SsmlText text, int first, int last)
    {
        int shift = 0;
        while (first + shift < text.Ssml.Length
            && (text.TextIndexAt(first + shift) < 0 || char.IsWhiteSpace(text.Ssml[first + shift])))
        {
            shift++;
        }

        int start = text.TextIndexAt(first + shift);
        int lastAt = Math.Min(last + shift, text.Ssml.Length - 1);
        while (lastAt > first + shift && text.TextIndexAt(lastAt) < 0)
        {
            lastAt--;
        }

        int end = text.TextIndexAt(lastAt);
        return start < 0 || end < start ? null : (start, end - start + 1);
    }

    public void Dispose()
    {
        synthesizer.Dispose();
        oneCallAtATime.Dispose();
    }

    // The word track only: the sentence track's cues were seen to start mid-sentence (spike).
    private static List<WordTiming> WordsOf(SpeechSynthesisStream stream, SsmlText text, int sampleRate)
    {
        var words = new List<WordTiming>();
        IEnumerable<SpeechCue> cues = stream.TimedMetadataTracks
            .Where(track => track.Id == "SpeechWord")
            .SelectMany(track => track.Cues)
            .OfType<SpeechCue>();
        foreach (SpeechCue cue in cues)
        {
            if (cue.StartPositionInInput is int first
                && cue.EndPositionInInput is int last
                && TextRange(text, first, last) is (int start, int length))
            {
                words.Add(new WordTiming((int)Math.Round(cue.StartTime.TotalSeconds * sampleRate), start, length));
            }
        }

        return words;
    }

    private static Voice ToVoice(VoiceInformation voice) =>
        new(VoiceEngine.OneCore, voice.Id, voice.DisplayName, voice.Language);
}
