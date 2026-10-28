using System.Text.RegularExpressions;
using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Tests;

public class SupportedExtensionsSyncTests
{
    [Fact]
    public void CppAndCSharpExtensionListsMatch()
    {
        string repoRoot = FindRepoRoot();
        string cppHeaderPath = Path.Combine(repoRoot, "src", "ClickToSpeech.ShellExtension", "SupportedExtensions.h");

        string[] cppExtensions = ExtractQuotedItems(cppHeaderPath, "SupportedExtensions", @"L""([^""]+)""");
        IReadOnlyList<string> csharpExtensions = DocumentReader.SupportedExtensions;

        Assert.NotEmpty(cppExtensions);
        Assert.NotEmpty(csharpExtensions);

        Assert.Equal(
            csharpExtensions.OrderBy(x => x, StringComparer.Ordinal),
            cppExtensions.OrderBy(x => x, StringComparer.Ordinal)
        );
    }

    private static string[] ExtractQuotedItems(string path, string arrayName, string quotedItemPattern)
    {
        string source = File.ReadAllText(path);

        Match arrayLiteral = Regex.Match(source, $@"{arrayName}\s*=\s*\{{(?<items>[^}}]*)\}}");
        Assert.True(arrayLiteral.Success, $"Could not find the {arrayName} array literal in {path}");

        return Regex.Matches(arrayLiteral.Groups["items"].Value, quotedItemPattern)
            .Select(m => m.Groups[1].Value)
            .ToArray();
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
