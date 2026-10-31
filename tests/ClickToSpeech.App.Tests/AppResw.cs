using System.Xml.Linq;

namespace ClickToSpeech.App.Tests;

// The app's own en-us strings, read from the .resw source: ResourceLoader throws under the test host.
internal static class AppResw
{
    public static Dictionary<string, string> Load()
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
