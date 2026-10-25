using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace ClickToSpeech.Core.Tests.Synthesis;

// A conversion that stops partway must leave no temp file behind (spec §5) and must not touch a
// file already at the output path. Both stopping cases stop after the first segment, while the
// temp WAV exists and is open, so a cleanup that ran before the joiner closed it would throw
// instead. The finished cases read the tags back through Windows, which is what a phone or
// Explorer shows.
public sealed class SpeechConverterTests : IDisposable
{
    private static readonly Voice FakeVoice = new(VoiceEngine.OneCore, "fake", "Fake", "en-GB");

    private static readonly IReadOnlyList<SpeechSegment> Segments =
    [
        new(BlockKind.Paragraph, "First paragraph."),
        new(BlockKind.Paragraph, "Second paragraph."),
        new(BlockKind.Paragraph, "Third paragraph."),
    ];

    private readonly string folder = Path.Combine(Path.GetTempPath(), $"SpeechConverterTests-{Guid.NewGuid()}");

    public SpeechConverterTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task ConvertAsync_ProviderFailsPartway_LeavesNoTempFilesAndTheExistingOutputAlone()
    {
        string outputPath = ExistingOutput();
        string[] tempFilesBefore = TempFiles();
        var provider = new FakeProvider(onSecondCall: () => throw new InvalidOperationException("engine failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ConvertAsync(outputPath, provider));

        Assert.Equal(tempFilesBefore, TempFiles());
        Assert.Equal([1, 2, 3], File.ReadAllBytes(outputPath));
        Assert.Equal([outputPath], Directory.GetFiles(folder));
    }

    [Fact]
    public async Task ConvertAsync_CancelledPartway_LeavesNoTempFilesAndTheExistingOutputAlone()
    {
        string outputPath = ExistingOutput();
        string[] tempFilesBefore = TempFiles();
        using var cancellation = new CancellationTokenSource();
        var provider = new FakeProvider(onFirstCall: cancellation.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ConvertAsync(outputPath, provider, cancellationToken: cancellation.Token));

        Assert.Equal(tempFilesBefore, TempFiles());
        Assert.Equal([1, 2, 3], File.ReadAllBytes(outputPath));
        Assert.Equal([outputPath], Directory.GetFiles(folder));
    }

    // The progress line's "12 min of 47 min" counts what was written, pauses included.
    [Fact]
    public async Task ConvertAsync_ReportsEachSegmentAndTheAudioWrittenSoFar()
    {
        var reports = new List<ConversionProgress>();

        ConvertedAudio converted = await ConvertAsync(
            Path.Combine(folder, "out.wav"), new FakeProvider(), progress: new SynchronousProgress(reports.Add));

        Assert.Equal([1, 2, 3], reports.Select(report => report.SegmentsDone));
        Assert.All(reports, report => Assert.Equal(3, report.SegmentCount));
        Assert.True(reports[1].AudioWritten > reports[0].AudioWritten + JoinPauses.BetweenParagraphs / 2);
        Assert.Equal(converted.Duration, reports[^1].AudioWritten);
    }

    [Theory]
    [InlineData(AudioFormat.Mp3, ".mp3")]
    [InlineData(AudioFormat.M4a, ".m4a")]
    [InlineData(AudioFormat.Wav, ".wav")]
    public async Task ConvertAsync_Finished_ReplacesTheTargetWithATaggedFileAndLeavesNothingBeside(
        AudioFormat format, string extension)
    {
        string outputPath = Path.Combine(folder, $"existing{extension}");
        File.WriteAllBytes(outputPath, [1, 2, 3]);
        string[] tempFilesBefore = TempFiles();

        await ConvertAsync(outputPath, new FakeProvider(), new AudioEncoding(format), new AudioTags("Café report", "Zira", 3));

        MusicProperties tags = await ReadTagsAsync(outputPath);
        Assert.Equal("Café report", tags.Title);
        Assert.Equal(AudioTags.Album, tags.Album);
        Assert.Equal(3u, tags.TrackNumber);
        Assert.True(tags.Duration > TimeSpan.FromSeconds(2));
        Assert.Equal(["Zira"], (string[]?)(await ReadPropertiesAsync(outputPath))["System.Music.Artist"]);
        Assert.Equal([outputPath], Directory.GetFiles(folder));
        Assert.Equal(tempFilesBefore, TempFiles());
    }

    // MusicProperties.TrackNumber = 0 writes a track "0", which players show; one file holding
    // several documents has no track number at all.
    [Theory]
    [InlineData(AudioFormat.Mp3, ".mp3")]
    [InlineData(AudioFormat.M4a, ".m4a")]
    [InlineData(AudioFormat.Wav, ".wav")]
    public async Task ConvertAsync_TrackNumberZero_WritesNoTrack(AudioFormat format, string extension)
    {
        string outputPath = Path.Combine(folder, $"out{extension}");

        await ConvertAsync(outputPath, new FakeProvider(), new AudioEncoding(format), new AudioTags("Title", "Zira"));

        Assert.False((await ReadPropertiesAsync(outputPath)).ContainsKey("System.Music.TrackNumber"));
    }

    [Theory]
    [InlineData(AudioQuality.Spoken, 64_000u)]
    [InlineData(AudioQuality.Standard, 128_000u)]
    public async Task ConvertAsync_Mp3_EncodesAtTheQualitysBitrate(AudioQuality quality, uint bitrate)
    {
        string outputPath = Path.Combine(folder, "out.mp3");

        await ConvertAsync(outputPath, new FakeProvider(), new AudioEncoding(AudioFormat.Mp3, quality));

        Assert.Equal(bitrate, (await ReadTagsAsync(outputPath)).Bitrate);
    }

    private string ExistingOutput()
    {
        string path = Path.Combine(folder, "existing.mp3");
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    private static Task<ConvertedAudio> ConvertAsync(
        string outputPath,
        IVoiceProvider provider,
        AudioEncoding? encoding = null,
        AudioTags? tags = null,
        IProgress<ConversionProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        SpeechConverter.ConvertAsync(
            new AudioOutput(Segments, outputPath, tags ?? new AudioTags("Title", "Fake")),
            encoding ?? new AudioEncoding(),
            provider,
            FakeVoice,
            new VoiceSettings(),
            progress,
            cancellationToken);

    private static async Task<MusicProperties> ReadTagsAsync(string path)
    {
        StorageFile file = await StorageFile.GetFileFromPathAsync(path);
        return await file.Properties.GetMusicPropertiesAsync();
    }

    // By key, because MusicProperties.Artist reads System.Music.AlbumArtist, not the artist players
    // show. A property the file doesn't have is left out of the result.
    private static async Task<IDictionary<string, object>> ReadPropertiesAsync(string path)
    {
        StorageFile file = await StorageFile.GetFileFromPathAsync(path);
        return await file.Properties.RetrievePropertiesAsync(["System.Music.Artist", "System.Music.TrackNumber"]);
    }

    private static string[] TempFiles() =>
        Directory.Exists(AppDataFolders.TempRoot) ? Directory.GetFiles(AppDataFolders.TempRoot).Order().ToArray() : [];

    // Progress<T> posts to the thread pool, so its reports could arrive after the call returns.
    private sealed class SynchronousProgress(Action<ConversionProgress> report) : IProgress<ConversionProgress>
    {
        public void Report(ConversionProgress value) => report(value);
    }

    // A second of a 440 Hz tone, loud enough to count as speech, with no quiet at either end.
    private sealed class FakeProvider(Action? onFirstCall = null, Action? onSecondCall = null) : IVoiceProvider
    {
        private const int SampleRate = 16000;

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

            short[] tone = Enumerable.Range(0, SampleRate)
                .Select(i => (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / SampleRate)))
                .ToArray();
            return Task.FromResult(new MonoPcm(SampleRate, tone));
        }
    }
}
