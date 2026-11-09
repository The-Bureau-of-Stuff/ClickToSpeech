using ClickToSpeech.App.State;

namespace ClickToSpeech.App.Tests;

// The skipped row's wording, from the app's own .resw (ResourceLoader throws under the test host).
// Gavin 2026-10-29: no "(s)"; one item and many each read naturally.
public class SkippedMessageTests
{
    private static readonly Lazy<Dictionary<string, string>> Strings = new(AppResw.Load);

    private static string Format(params SkippedItem[] items) => SkippedMessage.Format(items, key => Strings.Value[key])!;

    [Fact]
    public void Format_OneFileThatCantBeRead_NamesIt()
    {
        Assert.Equal("Skipped notes.png", Format(new SkippedItem("notes.png", SkipReason.CantBeRead)));
    }

    [Fact]
    public void Format_OneFileAlreadyAdded_SaysSo()
    {
        Assert.Equal(
            "Skipped report.docx: already added",
            Format(new SkippedItem("report.docx", SkipReason.AlreadyAdded)));
    }

    [Fact]
    public void Format_Many_CountsThemAndMarksEachRepeat()
    {
        Assert.Equal(
            "3 files skipped: a.png, already added: report.docx, b.zip",
            Format(
                new SkippedItem("a.png", SkipReason.CantBeRead),
                new SkippedItem("report.docx", SkipReason.AlreadyAdded),
                new SkippedItem("b.zip", SkipReason.CantBeRead)));
    }

    // Catches a reason falling through to the bare name, which would hide why the PDF isn't listed.
    [Theory]
    [InlineData(SkipReason.NoPasswordGiven, "Skipped locked.pdf (no password given)")]
    [InlineData(SkipReason.WrongPassword, "Skipped locked.pdf (wrong password)")]
    [InlineData(SkipReason.UnsupportedEncryption, "Skipped locked.pdf (uses encryption Windows can't open)")]
    public void Format_OneProtectedPdf_GivesTheReason(SkipReason reason, string expected)
    {
        Assert.Equal(expected, Format(new SkippedItem("locked.pdf", reason)));
    }

    [Fact]
    public void Format_Many_EachProtectedPdfCarriesItsReason()
    {
        Assert.Equal(
            "5 files skipped: a.png, already added: report.docx, b.pdf (no password given), c.pdf (wrong password), " +
                "d.pdf (uses encryption Windows can't open)",
            Format(
                new SkippedItem("a.png", SkipReason.CantBeRead),
                new SkippedItem("report.docx", SkipReason.AlreadyAdded),
                new SkippedItem("b.pdf", SkipReason.NoPasswordGiven),
                new SkippedItem("c.pdf", SkipReason.WrongPassword),
                new SkippedItem("d.pdf", SkipReason.UnsupportedEncryption)));
    }

    [Fact]
    public void Format_Nothing_IsNull()
    {
        Assert.Null(SkippedMessage.Format([], key => Strings.Value[key]));
    }
}
