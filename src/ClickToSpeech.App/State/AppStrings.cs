using Microsoft.Windows.ApplicationModel.Resources;

namespace ClickToSpeech.App.State;

// The app's own .resw strings for code outside the window. The loader is created on first use,
// not in a static field initializer: ResourceLoader throws under the unit-test host, and a field
// initializer would run as soon as a test touched the class (Bureau.Common lessons.md → Strings).
public static class AppStrings
{
    private static ResourceLoader? loader;

    public static string Get(string key) => (loader ??= new ResourceLoader()).GetString(key);
}
