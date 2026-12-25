using System.Globalization;
using System.Runtime.InteropServices;

namespace FrameBridge;

// The keyboard layouts installed in Windows, as the Frame's XKB layout
// names: the Frame types the PC's language by switching its X servers'
// layout (the agent's `layout` setting), since its keys travel as codes.
sealed class Layouts : ILayouts
{
    [DllImport("user32.dll")]
    static extern int GetKeyboardLayoutList(int count, IntPtr[]? list);
    [DllImport("user32.dll")]
    static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    const int WM_INPUTLANGCHANGEREQUEST = 0x50;

    static KeyboardLayout Describe(IntPtr layout) => new(layout, ToXkb(layout), ShortName(layout));

    public IReadOnlyList<KeyboardLayout> Installed()
    {
        var count = GetKeyboardLayoutList(0, null);
        var list = new IntPtr[count];
        GetKeyboardLayoutList(count, list);
        return Array.ConvertAll(list, Describe);
    }

    // The layout of the window the user types into on the PC.
    public KeyboardLayout? Current()
    {
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _));
        return layout == IntPtr.Zero ? null : Describe(layout);
    }

    // Makes the foreground window use `layout`, so the PC continues in the
    // language last typed on the Frame.
    public void Activate(KeyboardLayout layout) =>
        PostMessage(GetForegroundWindow(), WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, (IntPtr)layout.Id);

    static CultureInfo? Culture(IntPtr layout)
    {
        try
        {
            return CultureInfo.GetCultureInfo((int)((long)layout & 0xFFFF));
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    // The short name the indicator shows: RU, EN, DE...
    static string ShortName(IntPtr layout) =>
        Culture(layout)?.TwoLetterISOLanguageName.ToUpperInvariant() ?? "??";

    // XKB names differ from language codes where a country names the layout.
    static readonly Dictionary<string, string> ByLanguage = new()
    {
        ["en"] = "us", ["uk"] = "ua", ["be"] = "by", ["kk"] = "kz", ["ja"] = "jp", ["el"] = "gr",
        ["cs"] = "cz", ["da"] = "dk", ["sv"] = "se", ["et"] = "ee", ["sl"] = "si", ["sr"] = "rs",
        ["ko"] = "kr", ["hy"] = "am", ["ka"] = "ge", ["zh"] = "cn", ["vi"] = "vn", ["he"] = "il",
        ["ar"] = "ara", ["fa"] = "ir", ["sq"] = "al", ["nb"] = "no", ["nn"] = "no", ["ga"] = "ie",
        ["uz"] = "uz", ["az"] = "az", ["tg"] = "tj", ["ky"] = "kg", ["mn"] = "mn",
    };
    static readonly Dictionary<string, string> ByCulture = new()
    {
        ["en-GB"] = "gb", ["pt-BR"] = "br", ["fr-CA"] = "ca", ["fr-CH"] = "ch", ["de-CH"] = "ch",
        ["fr-BE"] = "be", ["nl-BE"] = "be", ["es-MX"] = "latam", ["sr-Latn-RS"] = "rs(latin)",
    };

    static string ToXkb(IntPtr layout)
    {
        var culture = Culture(layout);
        if (culture == null)
        {
            return "us";
        }
        if (ByCulture.TryGetValue(culture.Name, out var exact))
        {
            return exact;
        }
        var language = culture.TwoLetterISOLanguageName;
        return ByLanguage.TryGetValue(language, out var named) ? named : language;
    }
}
