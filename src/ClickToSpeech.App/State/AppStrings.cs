using Microsoft.Windows.ApplicationModel.Resources;

namespace ClickToSpeech.App.State;

// The app's own .resw strings for code outside the window. The loader is created on first use,
// not in a static field initializer: ResourceLoader throws under the unit-test host, and a field
// initializer would run as soon as a test touched the class (Bureau.Common lessons.md → Strings).
public static class AppStrings
{
    private static Func<string, string>? getString;

    public static string Get(string key) => (getString ??= new ResourceLoader().GetString)(key);

    // The tests' way in, for code that can't run without its strings (a save's progress line): they
    // hand over the .resw's own values, read from the source (AppResw).
    internal static void UseForTests(IReadOnlyDictionary<string, string> strings) => getString = key => strings[key];
}
