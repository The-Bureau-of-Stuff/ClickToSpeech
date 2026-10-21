using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Tests.Synthesis;

// A conversion that stops partway must leave no temp WAV behind (spec §5) and must not touch a
// file already at the output path. Both cases stop after the first segment, while the temp WAV
// exists and is open, so a cleanup that ran before the joiner closed it would throw instead.
public sealed class SpeechConverterTests : IDisposable
{
    private static readonly Voice FakeVoice = new(VoiceEngine.OneCore, "fake", "Fake", "en-GB");

    private readonly string folder = Path.Combine(Path.GetTempPath(), $"SpeechConverterTests-{Guid.NewGuid()}");
    private readonly string documentPath;
    private readonly string mp3Path;

    public SpeechConverterTests()
    {
        Directory.CreateDirectory(folder);
        documentPath = Path.Combine(folder, "doc.txt");
        mp3Path = Path.Combine(folder, "existing.mp3");
        File.WriteAllText(documentPath, "First paragraph.\n\nSecond paragraph.\n\nThird paragraph.");
        File.WriteAllBytes(mp3Path, [1, 2, 3]);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task ConvertToMp3Async_ProviderFailsPartway_LeavesNoTempFilesAndTheExistingOutputAlone()
    {
        string[] tempFilesBefore = TempFiles();
        var provider = new FakeProvider(onSecondCall: () => throw new InvalidOperationException("engine failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SpeechConverter.ConvertToMp3Async(
                documentPath, mp3Path, provider, FakeVoice, new VoiceSettings(), null, CancellationToken.None));

        Assert.Equal(tempFilesBefore, TempFiles());
        Assert.Equal([1, 2, 3], File.ReadAllBytes(mp3Path));
    }

    [Fact]
    public async Task ConvertToMp3Async_CancelledPartway_LeavesNoTempFilesAndTheExistingOutputAlone()
    {
        string[] tempFilesBefore = TempFiles();
        using var cancellation = new CancellationTokenSource();
        var provider = new FakeProvider(onFirstCall: cancellation.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SpeechConverter.ConvertToMp3Async(
                documentPath, mp3Path, provider, FakeVoice, new VoiceSettings(), null, cancellation.Token));

        Assert.Equal(tempFilesBefore, TempFiles());
        Assert.Equal([1, 2, 3], File.ReadAllBytes(mp3Path));
    }

    private static string[] TempFiles() =>
        Directory.Exists(AppDataFolders.TempRoot) ? Directory.GetFiles(AppDataFolders.TempRoot).Order().ToArray() : [];

    private sealed class FakeProvider(Action? onFirstCall = null, Action? onSecondCall = null) : IVoiceProvider
    {
        private int calls;

        public IReadOnlyList<Voice> ListVoices() => [FakeVoice];

        public Task<MonoPcm> SynthesizeSsmlAsync(
            Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken)
        {
            calls++;
            if (calls == 1)
            {
                onFirstCall?.Invoke();
            }
            else if (calls == 2)
            {
                onSecondCall?.Invoke();
            }

            return Task.FromResult(new MonoPcm(16000, [0, 5000, -5000, 0]));
        }
    }
}
