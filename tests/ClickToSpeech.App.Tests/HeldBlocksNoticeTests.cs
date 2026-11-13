using ClickToSpeech.App.Layout;
using ClickToSpeech.App.ViewModels;

namespace ClickToSpeech.App.Tests;

public class HeldBlocksNoticeTests
{
    // A drag holds round after round, and the message bar's own appearance can set off another:
    // the user is told once.
    [Fact]
    public void ShouldTell_OnlyTheFirstTime_ForADocument()
    {
        var notice = new HeldBlocksNotice();
        var book = new DocumentItem(@"C:\Docs\book.pdf");

        Assert.True(notice.ShouldTell(book));
        Assert.False(notice.ShouldTell(book));
        Assert.False(notice.ShouldTell(book));
    }

    [Fact]
    public void ShouldTell_AgainForAnotherDocument()
    {
        var notice = new HeldBlocksNotice();
        var book = new DocumentItem(@"C:\Docs\book.pdf");
        var other = new DocumentItem(@"C:\Docs\other.pdf");

        notice.ShouldTell(book);

        Assert.True(notice.ShouldTell(other));
    }

    // The same file added again is another row with its own text pane, so it is told about too.
    [Fact]
    public void ShouldTell_TellsEachRow_EvenForTheSameFile()
    {
        var notice = new HeldBlocksNotice();

        notice.ShouldTell(new DocumentItem(@"C:\Docs\book.pdf"));

        Assert.True(notice.ShouldTell(new DocumentItem(@"C:\Docs\book.pdf")));
    }
}
