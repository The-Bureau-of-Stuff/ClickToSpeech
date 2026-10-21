using System.Text;

namespace ClickToSpeech.App.State;

/// <summary>
/// The files the shell extension handed over at launch. Paths never travel on the command line
/// (a big Explorer selection blows past its ~32k character limit); the extension writes them to
/// temp files and passes <c>--list &lt;file&gt; [--skipped &lt;file&gt;]</c> instead. Without
/// <c>--list</c>, the arguments are document paths typed by hand (spec §6 M3: "launched manually
/// with file paths").
/// </summary>
public sealed record LaunchSelection(IReadOnlyList<string> FilePaths, IReadOnlyList<string> SkippedNames)
{
    public static readonly LaunchSelection Empty = new([], []);

    /// <summary>The .list file was named but couldn't be read, so the user's selection is lost.</summary>
    public bool ListUnreadable { get; init; }

    /// <summary>Why a .list or .skipped file couldn't be read; the caller logs these.</summary>
    public IReadOnlyList<Exception> ReadFailures { get; init; } = [];

    // Both temp files are deleted once read: nothing else cleans that folder, and every
    // right-click would otherwise leave two files behind. A file that has gone (a temp sweep) or
    // can't be opened never throws from here: the window must still open, or a failed right-click
    // ends in nothing visible.
    public static LaunchSelection ReadAndDeleteFromArgs(IReadOnlyList<string> cmdArgs)
    {
        string? listPath = FindArgValue(cmdArgs, "--list");
        if (listPath is null)
        {
            // Made absolute: the window title and the readers need the folder, and a relative
            // path would resolve against whatever folder the app happened to start in.
            List<string> typedPaths = cmdArgs.Where(arg => !arg.StartsWith("--")).Select(Path.GetFullPath).ToList();
            return typedPaths.Count > 0 ? new LaunchSelection(typedPaths, []) : Empty;
        }

        var failures = new List<Exception>();
        string[]? filePaths = TryReadAndDeleteTempFile(listPath, failures);

        string? skippedPath = FindArgValue(cmdArgs, "--skipped");
        string[] skippedNames = (skippedPath is not null ? TryReadAndDeleteTempFile(skippedPath, failures) : null) ?? [];

        return new LaunchSelection(filePaths ?? [], skippedNames)
        {
            ListUnreadable = filePaths is null,
            ReadFailures = failures,
        };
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

    private static string[]? TryReadAndDeleteTempFile(string path, List<Exception> failures)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(path, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failures.Add(ex);
            return null;
        }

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
