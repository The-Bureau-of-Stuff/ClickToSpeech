using ClickToSpeech.App.Playback;
using ClickToSpeech.App.State;
using ClickToSpeech.App.ViewModels;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;
using ClickToSpeech.Tests.Shared;

namespace ClickToSpeech.App.Tests;

// Read aloud from the view model's side, with fake voices and a player that hears nothing: the test
// reads the stream the view model hands the player, as the MediaStreamSource would. Every fake clip is
// one level unique to its call, so a sample read says which call (voice, pitch) made it.
public sealed class MainViewModelPlaybackTests : IDisposable
{
    private static readonly Voice Zira = new(VoiceEngine.OneCore, "zira", "Zira", "en-US");
    private static readonly Voice Mark = new(VoiceEngine.OneCore, "mark", "Mark", "en-US");
    private static readonly Voice David = new(VoiceEngine.Sapi5, "david", "David", "en-US");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static readonly IReadOnlyList<DocumentBlock> FourParagraphs =
    [
        new(BlockKind.Paragraph, "Paragraph one."),
        new(BlockKind.Paragraph, "Paragraph two."),
        new(BlockKind.Paragraph, "Paragraph three."),
        new(BlockKind.Paragraph, "Paragraph four."),
    ];

    private static readonly IReadOnlyList<DocumentBlock> AlphaDocument =
        [new(BlockKind.Paragraph, "Alpha one."), new(BlockKind.Paragraph, "Alpha two.")];

    private static readonly IReadOnlyList<DocumentBlock> BravoDocument =
        [new(BlockKind.Paragraph, "Bravo one."), new(BlockKind.Paragraph, "Bravo two.")];

    private readonly FakeProvider provider = new();
    private readonly FakePlayer player = new();
    private readonly string folder = Directory.CreateTempSubdirectory("ClickToSpeechPlaybackTests").FullName;
    private Func<string, Task<string?>>? askPassword;

    // A save's progress line needs the app's strings, which ResourceLoader can't load under the test host.
    public MainViewModelPlaybackTests() => AppStrings.UseForTests(AppResw.Load());

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void PlayOrPause_WhilePlaying_PausesAndThenResumes() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        Assert.True(viewModel.IsPlaying);
        Assert.True(player.IsSounding);

        await viewModel.PlayOrPauseAsync();

        Assert.True(viewModel.IsPaused);
        Assert.False(player.IsSounding);

        await viewModel.PlayOrPauseAsync();

        Assert.False(viewModel.IsPaused);
        Assert.True(player.IsSounding);
        Assert.Single(player.Streams);
    });

    // Pause pressed while the first sentence is still being synthesised: there is nothing in the
    // player to pause yet, so the stream must arrive paused.
    [Fact]
    public void PlayOrPause_BeforeTheFirstStream_HoldsThePause() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        var synthesised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Ready = _ => synthesised.Task;
        _ = viewModel.PlayOrPauseAsync();
        await viewModel.PlayOrPauseAsync();
        Assert.True(viewModel.IsPaused);

        synthesised.SetResult();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        Assert.False(player.IsSounding);
        await viewModel.PlayOrPauseAsync();
        Assert.True(player.IsSounding);
    });

    // The same gap at a change of engine: Zira's stream has ended and David's, at another sample rate,
    // is still being synthesised when Pause is pressed.
    [Fact]
    public void PlayOrPause_WhileTheNextEnginesStreamIsMade_HoldsThePause() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        var davidSynthesised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Ready = voice => voice == David ? davidSynthesised.Task : Task.CompletedTask;
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        viewModel.SelectedVoice = viewModel.Voices.Single(option => option.Voice == David);
        player.RaiseStreamEnded();

        await viewModel.PlayOrPauseAsync();
        Assert.True(viewModel.IsPaused);
        davidSynthesised.SetResult();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        Assert.Equal(FakeProvider.SapiSampleRate, player.Streams[1].SampleRate);
        Assert.False(player.IsSounding);
    });

    // Next and Previous count from the paragraph the player is at. The reader has made the whole
    // document here, so counting from where it is would go past the end.
    [Fact]
    public void NextParagraph_WithTheReaderAhead_PlaysFromTheOneAfterThePlayers() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = await PlayWithThePlayerAtParagraphTwoAsync();

        _ = viewModel.NextParagraphAsync();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal(["Paragraph three.", "Paragraph four."], heard.Select(call => call.Paragraph).Distinct());
    });

    [Fact]
    public void PreviousParagraph_WithTheReaderAhead_PlaysFromTheOneBeforeThePlayers() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = await PlayWithThePlayerAtParagraphTwoAsync();

        _ = viewModel.PreviousParagraphAsync();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal(
            ["Paragraph one.", "Paragraph two.", "Paragraph three.", "Paragraph four."],
            heard.Select(call => call.Paragraph).Distinct());
    });

    [Fact]
    public void PreviousParagraph_OnTheFirst_RestartsIt() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        player.SamplePosition = 0;

        _ = viewModel.PreviousParagraphAsync();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal("Paragraph one.", heard[0].Paragraph);
    });

    // On the last paragraph of the last document there is nowhere to go.
    [Fact]
    public void NextParagraph_OnTheLast_LeavesPlaybackAlone() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayFromParagraphAsync(3);
        await WaitUntilAsync(() => player.Streams.Count == 1);
        player.SamplePosition = 0;

        await viewModel.NextParagraphAsync();

        Assert.True(viewModel.IsPlaying);
        Assert.Single(player.Streams);
        Assert.Equal(0, player.StopCount);
    });

    // A removed document must not go on being read with no row left to say what is heard.
    [Fact]
    public void RemoveSelected_ThePlayingDocument_StopsPlayback() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.RemoveSelected([viewModel.Documents[0]]);

        Assert.False(viewModel.IsPlaying);
        Assert.Null(viewModel.Heard);
        Assert.Equal(0, await player.Streams[0].ReadAsync(new short[100], CancellationToken.None).WaitAsync(Timeout));
    });

    // A document above the one Play started on was never going to be played.
    [Fact]
    public void RemoveSelected_ADocumentBeforeThePlayingOne_PlaysOn() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        var other = new DocumentItem("other.txt");
        other.ApplyText(FourParagraphs);
        viewModel.Documents.Insert(0, other);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.RemoveSelected([other]);

        Assert.True(viewModel.IsPlaying);
        Assert.Equal(0, player.StopCount);
    });

    // One further down is queued to play next, and the engine can't take it back.
    [Fact]
    public void RemoveSelected_ADocumentStillToPlay_StopsPlayback() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.RemoveSelected([viewModel.Documents[1]]);

        Assert.False(viewModel.IsPlaying);
        Assert.Equal(1, player.StopCount);
    });

    // Playback carries on down the list in its order, passing over a row that couldn't be read, as a
    // one-file save does (Gavin 2026-10-29).
    [Fact]
    public void Play_CarriesOnDownTheListPassingOverUnreadableRows() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, null, BravoDocument);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[0]);

        Assert.Equal(
            ["Alpha one.", "Alpha two.", "Bravo one.", "Bravo two."], heard.Select(call => call.Paragraph).Distinct());
        Assert.Equal([viewModel.Documents[0], viewModel.Documents[2]], viewModel.DocumentsToConvert());
    });

    // Play on a later document starts there and doesn't go back to the ones above it.
    [Fact]
    public void Play_FromALaterDocument_LeavesTheOnesAboveIt() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        viewModel.SelectedDocument = viewModel.Documents[1];
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[0]);

        Assert.Equal(["Bravo one.", "Bravo two."], heard.Select(call => call.Paragraph).Distinct());
    });

    // Documents added while playing join the end of what will be played (Gavin 2026-10-29).
    [Fact]
    public void AddFiles_WhilePlaying_IsPlayedAfterTheOthers() => SingleThreadContext.Run(async () =>
    {
        string path = Path.Combine(folder, "added.txt");
        File.WriteAllText(path, "An added paragraph.");
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        await viewModel.AddFilesAsync([path], []);
        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[0]);

        Assert.Equal(
            ["Alpha one.", "Alpha two.", "Bravo one.", "Bravo two.", "An added paragraph."],
            heard.Select(call => call.Paragraph).Distinct());
    });

    // When the player moves into the next document the list selection follows, so the text pane shows
    // what is being read (Gavin 2026-10-29).
    [Fact]
    public void Heard_InTheNextDocument_SelectsIt() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        long bravo = ClipStart(await ReadToEndAsync(player.Streams[0]), "Bravo one.");
        Assert.Same(viewModel.Documents[0], viewModel.SelectedDocument);

        HeardText? heard = HeardAt(viewModel, bravo);

        Assert.Equal(new HeardText(viewModel.Documents[1], 0, 0, 0), heard);
        Assert.Same(viewModel.Documents[1], viewModel.SelectedDocument);
    });

    // A document the user selects while playing stays shown: only a move into another document selects.
    [Fact]
    public void Heard_WithinTheSameDocument_LeavesTheUsersSelection() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        long alphaTwo = ClipStart(await ReadToEndAsync(player.Streams[0]), "Alpha two.");

        viewModel.SelectedDocument = viewModel.Documents[1];
        HeardAt(viewModel, alphaTwo);

        Assert.Same(viewModel.Documents[1], viewModel.SelectedDocument);
    });

    [Fact]
    public void NextParagraph_OnADocumentsLast_PlaysTheNextDocumentsFirst() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        HeardAt(viewModel, ClipStart(await ReadToEndAsync(player.Streams[0]), "Alpha two."));

        _ = viewModel.NextParagraphAsync();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal(["Bravo one.", "Bravo two."], heard.Select(call => call.Paragraph).Distinct());
        Assert.Same(viewModel.Documents[1], viewModel.SelectedDocument);
    });

    [Fact]
    public void PreviousParagraph_OnADocumentsFirst_PlaysTheDocumentBeforesLast() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, null, BravoDocument);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        HeardAt(viewModel, ClipStart(await ReadToEndAsync(player.Streams[0]), "Bravo one."));
        Assert.Same(viewModel.Documents[2], viewModel.SelectedDocument);

        _ = viewModel.PreviousParagraphAsync();
        await WaitUntilAsync(() => player.Streams.Count == 2);

        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal(["Alpha two.", "Bravo one.", "Bravo two."], heard.Select(call => call.Paragraph).Distinct());
        Assert.Same(viewModel.Documents[0], viewModel.SelectedDocument);
    });

    // Reordering and Undo stop playback (Gavin 2026-10-29): it plays in the list's order.
    [Fact]
    public void ReverseOrder_WhilePlaying_StopsPlayback() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.ReverseOrder();

        Assert.False(viewModel.IsPlaying);
        Assert.Equal(1, player.StopCount);
    });

    [Fact]
    public void MoveSelected_WhilePlaying_StopsPlayback() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.MoveSelected([viewModel.Documents[1]], -1);

        Assert.False(viewModel.IsPlaying);
    });

    // An undo that puts a removed document back would otherwise leave it out of what plays.
    [Fact]
    public void Undo_WhilePlaying_StopsPlayback() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        viewModel.RemoveSelected([viewModel.Documents[1]]);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.Undo();

        Assert.Equal(2, viewModel.Documents.Count);
        Assert.False(viewModel.IsPlaying);
    });

    // A voice that fails reaches the window with its name, for the message bar, and playback ends.
    [Fact]
    public void Play_WithAVoiceThatFails_ReportsThatVoice() => SingleThreadContext.Run(async () =>
    {
        provider.Ready = voice => voice == Mark ? Task.FromException(new InvalidOperationException("broken")) : Task.CompletedTask;
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        viewModel.SelectedVoice = viewModel.Voices.Single(option => option.Voice == Mark);
        var failed = new List<Voice>();
        viewModel.PlaybackVoiceFailed += (_, voice) => failed.Add(voice);

        await viewModel.PlayOrPauseAsync().WaitAsync(Timeout);

        Assert.Equal([Mark], failed);
        Assert.False(viewModel.IsPlaying);
        Assert.Empty(player.Streams);
    });

    // A failure that isn't a voice's (the media player refusing the stream) ends the run cleanly rather
    // than leaving Play showing Pause over silence with synthesis still running.
    [Fact]
    public void Play_WhenThePlayerFails_StopsPlaybackAndItsSynthesis() => SingleThreadContext.Run(async () =>
    {
        player.PlayFailure = new InvalidOperationException("refused");
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        var failed = new List<Voice>();
        viewModel.PlaybackVoiceFailed += (_, voice) => failed.Add(voice);

        await viewModel.PlayOrPauseAsync().WaitAsync(Timeout);
        int callsAtStop = provider.Calls.Count;
        await Task.Delay(200);

        Assert.False(viewModel.IsPlaying);
        Assert.Null(viewModel.Heard);
        Assert.Equal(callsAtStop, provider.Calls.Count);
        Assert.Empty(failed);
        Assert.True(viewModel.HadProblemsThisSession());
    });

    // [ready, loading, ready]: the first document runs out while the second is still being read, so
    // playback waits for it rather than ending. Removing the one waited for carries on into the third.
    [Fact]
    public void Play_WithTheNextDocumentStillLoading_WaitsThenCarriesOnWhenItsRemoved() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument);
        var loading = new DocumentItem("loading.txt");
        viewModel.Documents.Add(loading);
        var bravo = new DocumentItem("bravo.txt");
        bravo.ApplyText(BravoDocument);
        viewModel.Documents.Add(bravo);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        PlaybackStream stream = player.Streams[0];
        Task<List<short>> reading = ReadToEndAsync(stream, Timeout * 3);
        await Task.Delay(500);
        Assert.False(reading.IsCompleted, "Playback ended with a document still being read.");

        viewModel.RemoveSelected([loading]);
        List<short> samples = await reading;

        Assert.True(viewModel.IsPlaying);
        Assert.Equal(
            ["Alpha one.", "Alpha two.", "Bravo one.", "Bravo two."],
            CallsIn(samples).Select(call => call.Paragraph).Distinct());
    });

    // The same with the middle document a real scan whose OCR finishes after the first document has
    // been heard: once read, it plays, then the third. Needs a Windows language with text recognition.
    [Fact]
    public void Play_WithTheNextDocumentStillLoading_CarriesOnIntoItOnceRead() => SingleThreadContext.Run(async () =>
    {
        using var scans = new ScannedPdfFixture();
        byte[] page = await ScannedPdfFixture.RenderPngAsync(
            scans.WriteTypeset(["Please find attached your building agreement documents for the project."]));
        MainViewModel viewModel = CreateViewModel(AlphaDocument);
        Task adding = viewModel.AddFilesAsync([scans.WriteScan(page, page)], []);
        await WaitUntilAsync(() => viewModel.Documents.Count == 2);
        DocumentItem scan = viewModel.Documents[1];
        var bravo = new DocumentItem("bravo.txt");
        bravo.ApplyText(BravoDocument);
        viewModel.Documents.Add(bravo);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        Task<List<short>> reading = ReadToEndAsync(player.Streams[0], TimeSpan.FromSeconds(60));
        await Task.Delay(300);
        Assert.True(scan.IsLoading, "The scan was read before the first document had been heard.");
        Assert.False(reading.IsCompleted, "Playback ended with a document still being read.");

        await adding;
        List<string> heard = CallsIn(await reading).Select(call => call.Paragraph).Distinct().ToList();

        Assert.True(scan.HasText);
        Assert.Equal(["Alpha one.", "Alpha two."], heard.Take(2));
        Assert.Equal(["Bravo one.", "Bravo two."], heard.TakeLast(2));
        Assert.True(heard.Count > 4, "The scan's text wasn't played between them.");
    });

    // [ready, locked, ready]: playback waits on the PDF while its prompt is open. Skipping it must carry
    // on into the third document: going through StopPlaybackOfAny would end the whole run, and not
    // queuing again would leave it waiting for ever.
    [Fact]
    public void Play_WaitingOnAProtectedPdf_CarriesOnWhenItsSkipped() => SingleThreadContext.Run(async () =>
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        askPassword = _ => answer.Task;
        string locked = Path.Combine(folder, "locked.pdf");
        EncryptedPdfFixture.Write(
            locked, PdfEncryption.Rc4, "secret", "owner", new EncryptedPdfPage(["Never heard, as it is never opened."]));
        MainViewModel viewModel = CreateViewModel(AlphaDocument);
        Task adding = viewModel.AddFilesAsync([locked], []);
        await WaitUntilAsync(() => viewModel.Documents.Count == 2);
        var bravo = new DocumentItem("bravo.txt");
        bravo.ApplyText(BravoDocument);
        viewModel.Documents.Add(bravo);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        Task<List<short>> reading = ReadToEndAsync(player.Streams[0], Timeout * 3);
        await Task.Delay(500);
        Assert.False(reading.IsCompleted, "Playback ended with a prompt still open.");

        answer.SetResult(null);
        List<short> samples = await reading;
        await adding;

        Assert.True(viewModel.IsPlaying);
        Assert.Equal(0, player.StopCount);
        Assert.Equal(
            ["Alpha one.", "Alpha two.", "Bravo one.", "Bravo two."],
            CallsIn(samples).Select(call => call.Paragraph).Distinct());
    });

    // Any error other than a skipped file holds the rating prompt back (Gavin 2026-10-31).
    [Fact]
    public void Play_WithAVoiceThatFails_HoldsBackTheRatingPrompt() => SingleThreadContext.Run(async () =>
    {
        provider.Ready = voice => voice == Mark ? Task.FromException(new InvalidOperationException("broken")) : Task.CompletedTask;
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        viewModel.SelectedVoice = viewModel.Voices.Single(option => option.Voice == Mark);
        Assert.False(viewModel.HadProblemsThisSession());

        await viewModel.PlayOrPauseAsync().WaitAsync(Timeout);

        Assert.True(viewModel.HadProblemsThisSession());
    });

    // Gavin's Dorian Gray (2026-11-12) was estimated 34% longer alone than behind Alice: the voice was
    // timed once, on the first document's text, for every document. Here Alpha's clips last twice as
    // long a character as Bravo's, and Bravo's estimate must not change when Alpha goes before it.
    [Fact]
    public void Estimate_OfADocument_DoesNotDependOnTheOneBeforeIt() => SingleThreadContext.Run(async () =>
    {
        provider.ClipLengthFor = ssml => ssml.Contains("Alpha") ? 2 * FakeProvider.ClipLength : FakeProvider.ClipLength;
        MainViewModel alone = CreateViewModel(BravoDocument);
        await WaitUntilAsync(() => alone.Documents[0].EstimatedDuration is not null);
        MainViewModel behindAlpha = CreateViewModel(AlphaDocument, BravoDocument);
        await WaitUntilAsync(() => behindAlpha.Documents[1].EstimatedDuration is not null);

        Assert.Equal(alone.Documents[0].EstimatedDuration, behindAlpha.Documents[1].EstimatedDuration);
    });

    // Time remaining runs to the end of the last document queued, not of the one heard.
    [Fact]
    public void TimeRemaining_CountsTheDocumentsStillToPlay() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(AlphaDocument, BravoDocument);
        await WaitUntilAsync(() => viewModel.Documents[1].EstimatedDuration is not null);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        TimeSpan both = viewModel.TimeRemaining!.Value;

        HeardAt(viewModel, ClipStart(await ReadToEndAsync(player.Streams[0]), "Bravo one."));

        Assert.Equal(viewModel.Documents[1].EstimatedDuration, viewModel.TimeRemaining);
        Assert.True(both > viewModel.Documents[1].EstimatedDuration!.Value * 1.9, $"{both} covers one document only.");
    });

    [Fact]
    public void Undo_OfTheAddOfThePlayingDocument_StopsPlayback() => SingleThreadContext.Run(async () =>
    {
        string path = Path.Combine(folder, "added.txt");
        File.WriteAllText(path, "An added paragraph.");
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        await viewModel.AddFilesAsync([path], []);
        viewModel.SelectedDocument = viewModel.Documents[1];
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.Undo();

        Assert.Single(viewModel.Documents);
        Assert.False(viewModel.IsPlaying);
        Assert.Equal(1, player.StopCount);
    });

    // Stop cancels synthesis as well as the sound (Gavin 2026-10-29): the stream ends and the look-ahead
    // makes no further call.
    [Fact]
    public void StopPlayback_EndsTheStreamAndItsSynthesis() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        viewModel.StopPlayback();
        int callsAtStop = provider.Calls.Count;

        Assert.False(viewModel.IsPlaying);
        Assert.Equal(1, player.StopCount);
        Assert.Equal(0, await player.Streams[0].ReadAsync(new short[100], CancellationToken.None).WaitAsync(Timeout));
        await Task.Delay(200);
        Assert.Equal(callsAtStop, provider.Calls.Count);
    });

    // The Play button must turn back from Pause once the document has been heard to its end.
    [Fact]
    public void StreamEnded_AfterTheLastParagraph_EndsPlayback() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        await ReadToEndAsync(player.Streams[0]);

        player.RaiseStreamEnded();
        await WaitUntilAsync(() => !viewModel.IsPlaying);

        Assert.Single(player.Streams);
    });

    // A save stops playback before it synthesises: calls are serialised per engine (spec §4.4).
    [Fact]
    public void Save_WhilePlaying_StopsPlaybackFirst() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        Assert.True(viewModel.CanSave);
        using var cancellation = new CancellationTokenSource();

        Task<SaveResult> save = viewModel.SaveOneFileAsync(Path.Combine(folder, "never-written.wav"), cancellation.Token);

        Assert.False(viewModel.IsPlaying);
        Assert.Equal(1, player.StopCount);
        Assert.Equal(0, await player.Streams[0].ReadAsync(new short[100], CancellationToken.None).WaitAsync(Timeout));
        cancellation.Cancel();
        await save.WaitAsync(Timeout);
    });

    // Editing is locked for the whole of a save (Gavin 2026-11-04), and so is Play, which would wait on
    // the engine the save is using. Bravo was moved first, so Undo has a step it could take.
    [Fact]
    public void Edits_WhileSaving_AreIgnored() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = await CreateViewModelReadyToSaveAsync(AlphaDocument, BravoDocument);
        DocumentItem alpha = viewModel.Documents[0];
        DocumentItem bravo = viewModel.Documents[1];
        viewModel.MoveSelected([bravo], -1);
        string another = Path.Combine(folder, "another.txt");
        File.WriteAllText(another, "Another document.");
        var synthesised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Ready = _ => synthesised.Task;
        using var cancellation = new CancellationTokenSource();
        Task<SaveResult> save = viewModel.SaveOneFileAsync(Path.Combine(folder, "saved.wav"), cancellation.Token);
        Assert.False(viewModel.CanEdit);

        viewModel.Undo();
        viewModel.MoveSelected([bravo], 1);
        viewModel.RemoveSelected([alpha]);
        viewModel.ReverseOrder();
        viewModel.ApplySort(SortOrder.NameNatural);
        await viewModel.AddFilesAsync([another], []);
        await viewModel.PlayOrPauseAsync();
        await viewModel.PlayFromParagraphAsync(0);

        Assert.Equal([bravo, alpha], viewModel.Documents);
        Assert.False(viewModel.IsPlaying);
        Assert.False(viewModel.CanPlay);
        Assert.Empty(player.Streams);
        cancellation.Cancel();
        await save.WaitAsync(Timeout);
    });

    [Fact]
    public void Editing_AfterACancelledSave_ComesBack() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = await CreateViewModelReadyToSaveAsync(AlphaDocument, BravoDocument);
        var synthesised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.Ready = _ => synthesised.Task;
        using var cancellation = new CancellationTokenSource();
        Task<SaveResult> save = viewModel.SaveOneFileAsync(Path.Combine(folder, "saved.wav"), cancellation.Token);
        Assert.False(viewModel.CanEdit);

        cancellation.Cancel();
        SaveResult result = await save.WaitAsync(Timeout);

        Assert.True(result.WasCancelled);
        AssertEditingIsBack(viewModel);
    });

    [Fact]
    public void Editing_AfterAFailedSave_ComesBack() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = await CreateViewModelReadyToSaveAsync(AlphaDocument, BravoDocument);
        provider.Ready = _ => Task.FromException(new InvalidOperationException("The engine broke."));

        SaveResult result = await viewModel.SaveOneFileAsync(Path.Combine(folder, "saved.wav"), CancellationToken.None)
            .WaitAsync(Timeout);

        Assert.NotNull(result.Failure);
        Assert.False(result.WasCancelled);
        AssertEditingIsBack(viewModel);
    });

    // The save's first act is its progress line, before any engine call; with its string missing it throws
    // there. That has to be inside the save's try too, or editing stays locked for good.
    [Fact]
    public void Editing_AfterASaveFailingBeforeItsFirstSegment_ComesBack() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = await CreateViewModelReadyToSaveAsync(AlphaDocument, BravoDocument);
        Dictionary<string, string> strings = AppResw.Load();
        strings.Remove("SaveProgressNoTotalFormat");
        AppStrings.UseForTests(strings);
        int callsBeforeSave = provider.Calls.Count;

        SaveResult result = await viewModel.SaveOneFileAsync(Path.Combine(folder, "saved.wav"), CancellationToken.None)
            .WaitAsync(Timeout);

        Assert.IsType<KeyNotFoundException>(result.Failure);
        Assert.Equal(callsBeforeSave, provider.Calls.Count);
        AssertEditingIsBack(viewModel);
    });

    private static void AssertEditingIsBack(MainViewModel viewModel)
    {
        Assert.False(viewModel.IsSaving);
        Assert.True(viewModel.CanEdit);
        Assert.True(viewModel.CanPlay);
        DocumentItem alpha = viewModel.Documents[0];
        viewModel.RemoveSelected([alpha]);
        Assert.DoesNotContain(alpha, viewModel.Documents);
    }

    // Saved as WAV, which needs no encoder, once the voice is timed: the save's estimate then reuses that
    // timing, so a save held in Ready is held in its first segment, with the save already under way.
    private async Task<MainViewModel> CreateViewModelReadyToSaveAsync(params IReadOnlyList<DocumentBlock>?[] documents)
    {
        MainViewModel viewModel = CreateViewModel(documents);
        viewModel.OutputFormat = AudioFormat.Wav;
        await WaitUntilAsync(() => viewModel.Documents[0].EstimatedDuration is not null);
        return viewModel;
    }

    // Paragraphs two to four are already synthesised with Zira when the voice changes; what is heard
    // after paragraph one must be Mark all the same.
    [Fact]
    public void VoiceChange_WhilePlaying_IsHeardFromTheNextParagraph() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        await WaitUntilAsync(() => provider.Calls.Count(call => call.Voice == Zira) >= 1 + SpeechPlayback.LookAhead);

        viewModel.SelectedVoice = viewModel.Voices.Single(option => option.Voice == Mark);
        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[0]);

        Assert.Equal(4, heard.Select(call => call.Paragraph).Distinct().Count());
        Assert.All(heard, call => Assert.Equal(call.Paragraph == "Paragraph one." ? Zira : Mark, call.Voice));
    });

    [Fact]
    public void PitchChange_WhilePlaying_IsHeardFromTheNextParagraph() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        await WaitUntilAsync(() => provider.Calls.Count >= 1 + SpeechPlayback.LookAhead);

        viewModel.Pitch = VoicePitch.High;
        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[0]);

        Assert.All(heard, call => Assert.Equal(call.Paragraph != "Paragraph one.", call.Ssml.Contains("pitch='high'")));
    });

    // The voice is timed on both paragraphs (a document this short is sampled whole), whose fake clips
    // last 0.2 s a character and have no quiet. So the long paragraph is 106.2 s, the short one 6 s,
    // and both together that plus one paragraph pause. Once the player is in the short one, only it is
    // left.
    [Fact]
    public void TimeRemaining_CountsWhatIsLeftFromTheParagraphHeard() => SingleThreadContext.Run(async () =>
    {
        string longParagraph = string.Join(" ", Enumerable.Range(10, 14).Select(n => $"Sentence number {n} pads it out a bit."));
        string shortParagraph = "The short last one has thirty.";
        Assert.Equal(531, longParagraph.Length);
        Assert.Equal(30, shortParagraph.Length);
        provider.ClipLengthFor = ssml => ssml.Length > 500 ? 16000 * 531 / 5 : 16000 * 30 / 5;
        IReadOnlyList<DocumentBlock> blocks =
            [new(BlockKind.Paragraph, longParagraph), new(BlockKind.Paragraph, shortParagraph)];
        MainViewModel viewModel = CreateViewModel(blocks);
        await WaitUntilAsync(() => viewModel.Documents[0].EstimatedDuration is not null);

        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);

        Assert.InRange(viewModel.TimeRemaining!.Value.TotalSeconds, 112.2, 115);

        PlaybackStream stream = player.Streams[0];
        long length = (await ReadToEndAsync(stream)).Count;
        player.SamplePosition = length - 1;
        Assert.Equal(1, stream.ParagraphAt(player.SamplePosition).Block);
        player.RaisePositionChanged();

        Assert.InRange(viewModel.TimeRemaining!.Value.TotalSeconds, 5.99, 6.01);
    });

    // The pane lights what the player is at, not what the reader has reached. A word stays lit to the
    // end of its paragraph's clip; the pause after it belongs to the next paragraph, lit with no word
    // until its first word starts.
    [Fact]
    public void Heard_FollowsTheWordAtThePlayersPosition() => SingleThreadContext.Run(async () =>
    {
        provider.ReportsWords = true;
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        DocumentItem document = viewModel.Documents[0];
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        List<short> samples = await ReadToEndAsync(player.Streams[0]);
        long one = ClipStart(samples, "Paragraph one.");
        long two = ClipStart(samples, "Paragraph two.");
        Assert.True(two > one + FakeProvider.ClipLength, "No pause between the paragraphs.");

        Assert.Equal(new HeardText(document, 0, 0, 9), HeardAt(viewModel, one + FakeProvider.WordSample));
        Assert.Equal(new HeardText(document, 0, 10, 3), HeardAt(viewModel, one + FakeProvider.ClipLength - 1));
        Assert.Equal(new HeardText(document, 1, 0, 0), HeardAt(viewModel, two - 1));
        Assert.Equal(new HeardText(document, 1, 0, 0), HeardAt(viewModel, two + FakeProvider.WordSample - 1));
        Assert.Equal(new HeardText(document, 1, 0, 9), HeardAt(viewModel, two + FakeProvider.WordSample));
        Assert.Equal(new HeardText(document, 1, 10, 3), HeardAt(viewModel, two + FakeProvider.SecondWordSample));
    });

    [Fact]
    public void Heard_AVoiceWithoutWords_LightsTheParagraphOnly() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        long two = ClipStart(await ReadToEndAsync(player.Streams[0]), "Paragraph two.");

        Assert.Equal(new HeardText(viewModel.Documents[0], 1, 0, 0), HeardAt(viewModel, two + FakeProvider.SecondWordSample));
    });

    // Paused keeps the word lit; Stop clears it (the PROGRESS note).
    [Fact]
    public void Heard_StaysLitWhilePausedAndIsClearedByStop() => SingleThreadContext.Run(async () =>
    {
        provider.ReportsWords = true;
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        long one = ClipStart(await ReadToEndAsync(player.Streams[0]), "Paragraph one.");
        HeardText? lit = HeardAt(viewModel, one + FakeProvider.SecondWordSample);
        Assert.Equal(new HeardText(viewModel.Documents[0], 0, 10, 3), lit);

        await viewModel.PlayOrPauseAsync();
        Assert.True(viewModel.IsPaused);
        Assert.Equal(lit, viewModel.Heard);

        viewModel.StopPlayback();
        Assert.Null(viewModel.Heard);
    });

    // Stopped, a click plays from the paragraph clicked, which is lit before any audio.
    [Fact]
    public void PlayFromParagraph_WhileStopped_StartsThere() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);

        _ = viewModel.PlayFromParagraphAsync(2);

        Assert.True(viewModel.IsPlaying);
        Assert.Equal(new HeardText(viewModel.Documents[0], 2, 0, 0), viewModel.Heard);
        await WaitUntilAsync(() => player.Streams.Count == 1);
        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[0]);
        Assert.Equal(["Paragraph three.", "Paragraph four."], heard.Select(call => call.Paragraph).Distinct());
    });

    // Playing, a click moves playback: the stream playing ends and its synthesis with it, and a new one
    // starts at the paragraph clicked, which may be behind the one playing.
    [Fact]
    public void PlayFromParagraph_WhilePlaying_MovesPlaybackThere() => SingleThreadContext.Run(async () =>
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayFromParagraphAsync(3);
        await WaitUntilAsync(() => player.Streams.Count == 1);

        _ = viewModel.PlayFromParagraphAsync(1);
        await WaitUntilAsync(() => player.Streams.Count == 2);

        Assert.Equal(1, player.StopCount);
        Assert.Equal(0, await player.Streams[0].ReadAsync(new short[100], CancellationToken.None).WaitAsync(Timeout));
        List<FakeProvider.Call> heard = await HeardCallsAsync(player.Streams[1]);
        Assert.Equal(
            ["Paragraph two.", "Paragraph three.", "Paragraph four."], heard.Select(call => call.Paragraph).Distinct());
    });

    // The whole document read into the first stream, as far ahead of the player as a reader can be,
    // with the player at the start of paragraph two.
    private async Task<MainViewModel> PlayWithThePlayerAtParagraphTwoAsync()
    {
        MainViewModel viewModel = CreateViewModel(FourParagraphs);
        _ = viewModel.PlayOrPauseAsync();
        await WaitUntilAsync(() => player.Streams.Count == 1);
        player.SamplePosition = ClipStart(await ReadToEndAsync(player.Streams[0]), "Paragraph two.");
        Assert.Equal(1, player.Streams[0].ParagraphAt(player.SamplePosition).Block);
        return viewModel;
    }

    private HeardText? HeardAt(MainViewModel viewModel, long samplePosition)
    {
        player.SamplePosition = samplePosition;
        player.RaisePositionChanged();
        return viewModel.Heard;
    }

    // Where in the stream's samples the clip synthesised for paragraph starts.
    private long ClipStart(List<short> samples, string paragraph)
    {
        IReadOnlyList<FakeProvider.Call> calls = provider.Calls;
        int start = samples.FindIndex(sample => sample != 0 && calls[FakeProvider.CallOf(sample)].Paragraph == paragraph);
        Assert.True(start >= 0, $"No clip for {paragraph}");
        return start;
    }

    // The voice is chosen after the documents have text, as at launch, so the estimate is timed on them.
    // A null document is a row that couldn't be read. The first is selected.
    private MainViewModel CreateViewModel(params IReadOnlyList<DocumentBlock>?[] documents)
    {
        var viewModel = new MainViewModel(null!, null!, _ => provider, () => player, askPassword)
        {
            Voices = [new VoiceOption(Zira), new VoiceOption(Mark), new VoiceOption(David)],
        };
        for (int index = 0; index < documents.Length; index++)
        {
            var document = new DocumentItem($"document{index}.txt");
            if (documents[index] is IReadOnlyList<DocumentBlock> blocks)
            {
                document.ApplyText(blocks);
            }
            else
            {
                document.ApplyError("Unreadable.");
            }

            viewModel.Documents.Add(document);
        }

        viewModel.SelectedDocument = viewModel.Documents[0];
        viewModel.SelectedVoice = viewModel.Voices[0];
        return viewModel;
    }

    // Each read may wait up to readTimeout (Timeout unless given) for synthesis, or for a document read.
    private static async Task<List<short>> ReadToEndAsync(PlaybackStream stream, TimeSpan? readTimeout = null)
    {
        var samples = new List<short>();
        var buffer = new short[4096];
        int count;
        while ((count = await stream.ReadAsync(buffer, CancellationToken.None).WaitAsync(readTimeout ?? Timeout)) > 0)
        {
            samples.AddRange(buffer[..count]);
        }

        return samples;
    }

    // The calls whose audio the stream carried, in the order heard; the joins' silence is left out.
    private async Task<List<FakeProvider.Call>> HeardCallsAsync(PlaybackStream stream) =>
        CallsIn(await ReadToEndAsync(stream));

    private List<FakeProvider.Call> CallsIn(List<short> samples)
    {
        IReadOnlyList<FakeProvider.Call> calls = provider.Calls;
        return samples
            .Where(sample => sample != 0)
            .Distinct()
            .Select(level => calls[FakeProvider.CallOf(level)])
            .ToList();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        DateTime giveUp = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < giveUp, "Timed out waiting.");
            await Task.Delay(10);
        }
    }

    private sealed class FakePlayer : IPlaybackPlayer
    {
        public event EventHandler? StreamEnded;

        public event EventHandler? PositionChanged;

        public List<PlaybackStream> Streams { get; } = [];

        // Whether the speakers would be playing: Play starts the stream, as MediaPlayer's does, so a
        // view model that says paused while this is true is the bug a test can see.
        public bool IsSounding { get; private set; }

        public int StopCount { get; private set; }

        public long SamplePosition { get; set; }

        // Thrown by Play, as MediaPlayer can when it refuses a source.
        public Exception? PlayFailure { get; set; }

        public void Play(PlaybackStream stream, CancellationToken cancellationToken)
        {
            if (PlayFailure is not null)
            {
                throw PlayFailure;
            }

            Streams.Add(stream);
            IsSounding = true;
        }

        public void Pause() => IsSounding = false;

        public void Resume() => IsSounding = Streams.Count > 0;

        public void Stop()
        {
            StopCount++;
            IsSounding = false;
        }

        public void Dispose()
        {
        }

        public void RaiseStreamEnded() => StreamEnded?.Invoke(this, EventArgs.Empty);

        public void RaisePositionChanged() => PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class FakeProvider : IVoiceProvider
    {
        public const int ClipLength = 1000;
        public const int SapiSampleRate = 22050;
        public const int WordSample = 100;
        public const int SecondWordSample = 500;

        private readonly object callsLock = new();
        private readonly List<Call> calls = [];

        // Paragraph is the call's text with the markup taken out, which is the paragraph's own text
        // for every paragraph here short enough to be one sentence.
        public sealed record Call(Voice Voice, string Ssml, string Paragraph);

        public Func<string, int> ClipLengthFor { get; set; } = _ => ClipLength;

        // Each call waits for the voice's task before it returns: a test holds a synthesis with it.
        public Func<Voice, Task> Ready { get; set; } = _ => Task.CompletedTask;

        // Every clip then reports two words: its first 9 characters at WordSample and the 3 after the
        // space at SecondWordSample, which is "Paragraph" and "one" in "Paragraph one.".
        public bool ReportsWords { get; set; }

        public IReadOnlyList<Call> Calls
        {
            get
            {
                lock (callsLock)
                {
                    return calls.ToList();
                }
            }
        }

        public static int CallOf(short level) => (level - 1000) / 10;

        public IReadOnlyList<Voice> ListVoices() => [Zira, Mark, David];

        // At the engine's own rate, so a change to David is a change of stream.
        public async Task<SpokenClip> SynthesizeSsmlAsync(
            Voice voice, string ssml, double speakingRate, CancellationToken cancellationToken)
        {
            int index;
            lock (callsLock)
            {
                index = calls.Count;
                calls.Add(new Call(voice, ssml, string.Concat(SentencesOf(ssml))));
            }

            await Ready(voice).WaitAsync(cancellationToken);
            short level = (short)(1000 + (10 * index));
            short[] samples = Enumerable.Repeat(level, ClipLengthFor(ssml)).ToArray();
            WordTiming[] words = ReportsWords ? [new(WordSample, 0, 9), new(SecondWordSample, 10, 3)] : [];
            int sampleRate = voice.Engine == VoiceEngine.Sapi5 ? SapiSampleRate : 16000;
            return new SpokenClip(new MonoPcm(sampleRate, samples), words);
        }

        private static IEnumerable<string> SentencesOf(string ssml) =>
            ssml.Split("<s>").Skip(1).Select(part => part[..part.IndexOf("</s>", StringComparison.Ordinal)]);
    }
}
