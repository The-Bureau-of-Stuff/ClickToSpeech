using System.Xml.Linq;
using ClickToSpeech.App.State;

namespace ClickToSpeech.App.Tests;

// The skipped row's wording, from the app's own .resw (ResourceLoader throws under the test host).
// Gavin 2026-10-29: no "(s)"; one item and many each read naturally.
public class SkippedMessageTests
{
    private static readonly Lazy<Dictionary<string, string>> Strings = new(LoadResw);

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

    [Fact]
    public void Format_Nothing_IsNull()
    {
        Assert.Null(SkippedMessage.Format([], key => Strings.Value[key]));
    }

    private static Dictionary<string, string> LoadResw()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "ClickToSpeech.sln")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        string resw = Path.Combine(dir, "src", "ClickToSpeech.App", "Strings", "en-us", "Resources.resw");
        return XDocument.Load(resw).Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!);
    }
}
