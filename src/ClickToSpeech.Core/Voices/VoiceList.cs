namespace ClickToSpeech.Core.Voices;

public static class VoiceList
{
    private const string SapiSuffix = " Desktop";

    // Spec §4.3: one list from both engines. Microsoft installs its classic voices in both, the
    // SAPI5 copy named with " Desktop" ("Microsoft David" and "Microsoft David Desktop"), so a voice
    // is a duplicate when its name, less that suffix, and its language match one already listed.
    // The OneCore copy is kept. Sorted by language, then name, so a language's voices sit together.
    public static IReadOnlyList<Voice> Merge(IEnumerable<Voice> oneCoreVoices, IEnumerable<Voice> sapiVoices)
    {
        var seen = new HashSet<(string Name, string Language)>();
        var merged = new List<Voice>();
        foreach (Voice voice in oneCoreVoices.Concat(sapiVoices))
        {
            if (seen.Add(DuplicateKey(voice)))
            {
                merged.Add(voice);
            }
        }

        return merged
            .OrderBy(voice => voice.Language, StringComparer.OrdinalIgnoreCase)
            .ThenBy(voice => voice.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static (string Name, string Language) DuplicateKey(Voice voice)
    {
        string name = voice.Name.EndsWith(SapiSuffix, StringComparison.OrdinalIgnoreCase)
            ? voice.Name[..^SapiSuffix.Length]
            : voice.Name;
        return (name.ToUpperInvariant(), voice.Language.ToUpperInvariant());
    }
}
