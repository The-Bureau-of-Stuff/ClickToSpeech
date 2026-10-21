using ClickToSpeech.App.ViewModels;

namespace ClickToSpeech.App.Tests;

public class DocumentItemTests
{
    // Two paths run together, as a mistyped command line gives: File.GetLastWriteTimeUtc throws
    // on it, which once ended the launch with no window.
    [Fact]
    public void Constructor_MalformedPath_DoesNotThrow()
    {
        var item = new DocumentItem(@"C:\Docs\a.docx,C:\Docs\b.pdf");

        Assert.Equal(DateTimeOffset.MinValue, item.FileModifiedUtc);
        Assert.True(item.IsLoading);
    }
}
