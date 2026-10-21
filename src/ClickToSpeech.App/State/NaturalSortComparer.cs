using System.Runtime.InteropServices;

namespace ClickToSpeech.App.State;

// Matches Explorer's own file-list ordering (Chapter 2.docx before Chapter 10.docx), which a
// plain ordinal or culture string sort gets wrong.
public sealed class NaturalSortComparer : IComparer<string>
{
    public static readonly NaturalSortComparer Instance = new();

    public int Compare(string? x, string? y) => StrCmpLogicalW(x ?? string.Empty, y ?? string.Empty);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string psz1, string psz2);
}
