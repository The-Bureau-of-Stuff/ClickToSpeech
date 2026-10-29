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

    // Measures how far SAPI's word times are off (TimeScale). Here and not in Ssml.ForText, since
    // OneCore's times need no correction.
    private const string EndMark = "end";

    // SAPI's integer rate runs -10..10 for a third to three times normal speed, so one step is a
    // factor of 3^(1/10). Measured: -1 lengthened a paragraph by 9%, -2 by 21%.
    private static readonly double RateStepFactor = Math.Log(3) / 10;

    private static readonly int[] CommonSampleRates = [8000, 11025, 16000, 22050, 24000, 44100, 48000];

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

    public Task<SpokenClip> SynthesizeSsmlAsync(
        Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            lock (oneCallAtATime)
            {
                return Synthesize(voice, ssml, speakingRate);
            }
        }, cancellationToken);

    public void Dispose() => synthesizer.Dispose();

    // A word's start in the SSML's text, from SAPI's CharacterPosition: the SSML index where its
    // sentence's text starts, plus an index into that sentence's text with its entities decoded (spike),
    // so an &amp; earlier in the sentence doesn't push the words after it on. Null outside a sentence.
    public static int? TextStart(SsmlText text, int position)
    {
        const string SentenceTag = "<s>";
        if (position < SentenceTag.Length || position >= text.Ssml.Length)
        {
            return null;
        }

        int sentence = text.Ssml.LastIndexOf(SentenceTag, position - 1, StringComparison.Ordinal);
        int sentenceText = sentence + SentenceTag.Length;
        int sentenceStart = text.TextIndexAt(sentenceText);
        return sentence < 0 || sentenceStart < 0 ? null : sentenceStart + (position - sentenceText);
    }

    // SAPI's AudioPosition counts as if the audio were at the voice's own sample rate (16 kHz for
    // Microsoft's Desktop voices, 24 kHz for RHVoice), not the 22,050 Hz asked for, and that rate can't
    // be read (spike). A mark at the very end is on the same skewed scale, so the clip's length over
    // its position gives the factor, snapped to a common rate so it is exact.
    public static double TimeScale(int clipSamples, TimeSpan endMark)
    {
        double measured = clipSamples / (double)SampleRate / endMark.TotalSeconds;
        int nativeRate = CommonSampleRates.MinBy(rate => Math.Abs(Math.Log(rate / (double)SampleRate / measured)));
        return nativeRate / (double)SampleRate;
    }

    private SpokenClip Synthesize(Voice voice, string ssml, double speakingRate)
    {
        synthesizer.SelectVoice(voice.Id);
        synthesizer.Rate = Math.Clamp((int)Math.Round(Math.Log(speakingRate) / RateStepFactor), -10, 10);

        // Every SpeakProgress has arrived by the time SpeakSsml returns, on this thread or not (spike).
        var progress = new List<(TimeSpan Position, int Character, string? Text)>();
        TimeSpan? endMark = null;
        void OnProgress(object? sender, SpeakProgressEventArgs e)
        {
            lock (progress)
            {
                progress.Add((e.AudioPosition, e.CharacterPosition, e.Text));
            }
        }

        void OnBookmark(object? sender, BookmarkReachedEventArgs e)
        {
            if (e.Bookmark == EndMark)
            {
                endMark = e.AudioPosition;
            }
        }

        using var pcm = new MemoryStream();
        synthesizer.SetOutputToAudioStream(
            pcm, new SpeechAudioFormatInfo(SampleRate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
        synthesizer.SpeakProgress += OnProgress;
        synthesizer.BookmarkReached += OnBookmark;
        try
        {
            synthesizer.SpeakSsml(
                ssml.Insert(ssml.LastIndexOf("</speak>", StringComparison.Ordinal), $"<mark name='{EndMark}'/>"));
        }
        finally
        {
            synthesizer.SpeakProgress -= OnProgress;
            synthesizer.BookmarkReached -= OnBookmark;
            synthesizer.SetOutputToNull();
        }

        MonoPcm audio = MonoPcm.FromRawBytes(SampleRate, pcm.ToArray());
        lock (progress)
        {
            return new SpokenClip(audio, WordsOf(progress, new SsmlText(ssml), audio.Samples.Length, endMark));
        }
    }

    // Without the end mark the times could be up to 37% out (spike), which is worse than no word
    // highlight, so the clip then reports no words. CharacterCount is unusable (spike), so a word's
    // length is its Text's: RHVoice's includes the punctuation after it, Microsoft's doesn't.
    private static List<WordTiming> WordsOf(
        IEnumerable<(TimeSpan Position, int Character, string? Text)> progress,
        SsmlText text,
        int clipSamples,
        TimeSpan? endMark)
    {
        var words = new List<WordTiming>();
        if (endMark is not TimeSpan end || end <= TimeSpan.Zero)
        {
            return words;
        }

        double scale = TimeScale(clipSamples, end);
        foreach ((TimeSpan position, int character, string? spoken) in progress)
        {
            if (!string.IsNullOrEmpty(spoken) && TextStart(text, character) is int start)
            {
                int sample = (int)Math.Round(position.TotalSeconds * scale * SampleRate);
                words.Add(new WordTiming(sample, start, spoken.Length));
            }
        }

        return words;
    }
}
