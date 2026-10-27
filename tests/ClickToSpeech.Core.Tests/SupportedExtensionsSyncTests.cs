using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Tests;

public class SupportedExtensionsSyncTests
{
    [Fact]
    public void CppAndCSharpExtensionListsMatch()
    {
        string repoRoot = FindRepoRoot();
        string cppHeaderPath = Path.Combine(repoRoot, "src", "ClickToSpeech.ShellExtension", "SupportedExtensions.h");

        string cppHeader = File.ReadAllText(cppHeaderPath);

        // Extract the extensions from the C++ array: L".txt", L".md", L".docx", L".pdf"
        List<string> cppExtensions = [];
        int arrayStart = cppHeader.IndexOf("SupportedExtensions =");
        int braceOpen = cppHeader.IndexOf('{', arrayStart);
        int braceClose = cppHeader.IndexOf('}', braceOpen);
        string arrayContents = cppHeader.Substring(braceOpen + 1, braceClose - braceOpen - 1);

        foreach (string line in arrayContents.Split(','))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith("L\"") && trimmed.Contains("\""))
            {
                int startQuote = trimmed.IndexOf('"');
                int endQuote = trimmed.IndexOf('"', startQuote + 1);
                if (endQuote > startQuote)
                {
                    cppExtensions.Add(trimmed.Substring(startQuote + 1, endQuote - startQuote - 1));
                }
            }
        }

        List<string> csharpExtensions = [.. DocumentReader.SupportedExtensions];

        Assert.NotEmpty(cppExtensions);
        Assert.NotEmpty(csharpExtensions);

        cppExtensions.Sort();
        csharpExtensions.Sort();

        Assert.Equal(csharpExtensions, cppExtensions);
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "ClickToSpeech.sln")))
            {
                return dir;
            }
            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Could not find repository root (ClickToSpeech.sln).");
    }
}
