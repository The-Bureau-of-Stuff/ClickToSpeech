using System.Text;

namespace ClickToSpeech.App.State;

/// <summary>
/// The files the shell extension handed over at launch. Paths never travel on the command line
/// (a big Explorer selection blows past its ~32k character limit); the extension writes them to
/// temp files and passes <c>--list &lt;file&gt; [--skipped &lt;file&gt;]</c> instead.
/// </summary>
public sealed record LaunchSelection(IReadOnlyList<string> FilePaths, IReadOnlyList<string> SkippedNames)
{
    public static readonly LaunchSelection Empty = new([], []);

    // Both temp files are deleted once read: nothing else cleans that folder, and every
    // right-click would otherwise leave two files behind.
    public static LaunchSelection ReadAndDeleteFromArgs(IReadOnlyList<string> cmdArgs)
    {
        string? listPath = FindArgValue(cmdArgs, "--list");
        if (listPath is null)
        {
            return Empty;
        }

        string? skippedPath = FindArgValue(cmdArgs, "--skipped");
        string[] filePaths = ReadAndDeleteTempFile(listPath);
        string[] skippedNames = skippedPath is not null ? ReadAndDeleteTempFile(skippedPath) : [];
        return new LaunchSelection(filePaths, skippedNames);
    }

    private static string? FindArgValue(IReadOnlyList<string> cmdArgs, string name)
    {
        for (int i = 0; i < cmdArgs.Count - 1; i++)
        {
            if (cmdArgs[i] == name)
            {
                return cmdArgs[i + 1];
            }
        }

        return null;
    }

    private static string[] ReadAndDeleteTempFile(string path)
    {
        string[] lines = File.ReadAllLines(path, Encoding.UTF8);
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best-effort cleanup — a leftover temp file is untidy but harmless.
        }

        return lines;
    }
}
