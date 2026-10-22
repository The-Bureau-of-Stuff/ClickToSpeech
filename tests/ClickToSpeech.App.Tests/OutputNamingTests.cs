using ClickToSpeech.App.State;

namespace ClickToSpeech.App.Tests;

public sealed class OutputNamingTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"OutputNamingTests-{Guid.NewGuid():N}");

    public OutputNamingTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void OneFileStem_OneDocument_IsTheDocumentsOwnName()
    {
        Assert.Equal("Annual report", OutputNaming.OneFileStem([@"C:\Docs\Annual report.docx"]));
    }

    [Fact]
    public void OneFileStem_SeveralDocuments_IsADateStamp()
    {
        Assert.Equal(
            $"Speech_{DateTime.Now:yyyy-MM-dd}",
            OutputNaming.OneFileStem([@"C:\Docs\a.txt", @"C:\Docs\b.txt"]));
    }

    [Fact]
    public void PerDocumentFileName_DocumentName_SwapsTheExtension()
    {
        Assert.Equal(
            "Chapter one.m4a",
            OutputNaming.PerDocumentFileName(@"C:\Docs\Chapter one.pdf", 3, 5, FileNaming.DocumentName, ".m4a"));
    }

    // Padded to the batch's width, so a player sorting by name keeps 9 before 10.
    [Theory]
    [InlineData(3, 5, "03 Chapter.mp3")]
    [InlineData(9, 12, "09 Chapter.mp3")]
    [InlineData(7, 150, "007 Chapter.mp3")]
    public void PerDocumentFileName_Numbered_PadsToTheBatchWidth(int position, int count, string expected)
    {
        Assert.Equal(
            expected,
            OutputNaming.PerDocumentFileName(@"C:\Docs\Chapter.docx", position, count, FileNaming.Numbered, ".mp3"));
    }

    [Fact]
    public void ResolveCollision_NoExistingFile_ReturnsDesiredNameUnchanged()
    {
        Assert.Equal("Report.mp3", OutputNaming.ResolveCollision(folder, "Report.mp3"));
    }

    [Fact]
    public void ResolveCollision_ExistingFiles_AppendsTheFirstFreeNumber()
    {
        File.WriteAllText(Path.Combine(folder, "Report.mp3"), "");
        File.WriteAllText(Path.Combine(folder, "Report (2).mp3"), "");

        Assert.Equal("Report (3).mp3", OutputNaming.ResolveCollision(folder, "Report.mp3"));
    }
}
