using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace FrameBridge;

// The interface's words. Each language is a flat JSON object of key → text
// (Languages\<tag>.json, built in), and a translator can drop more into
// %APPDATA%\FrameBridge\languages without rebuilding. A key missing from
// the chosen language falls back to English, then to the key itself.
static class Ui
{
    static Dictionary<string, Dictionary<string, string>> languages_ = new();
    static Dictionary<string, string> current_ = new();
    static Dictionary<string, string> english_ = new();

    public static string Tag { get; private set; } = "en";

    // Language tags with their own names, built-in ones first.
    public static IEnumerable<(string Tag, string Name)> Available =>
        languages_.Select(language => (language.Key, language.Value.GetValueOrDefault("language.name", language.Key)))
                  .OrderBy(language => language.Key != "en").ThenBy(language => language.Item2);

    // The language the system shows its own interface in, if we have it.
    public static string SystemTag
    {
        get
        {
            var name = OperatingSystem.IsLinux() ? LocaleTag(Environment.GetEnvironmentVariable) : CultureInfo.CurrentUICulture.Name;
            var language = name.Split('-')[0];
            return languages_.ContainsKey(name) ? name : languages_.ContainsKey(language) ? language : "en";
        }
    }

    // "ru-RU" for LANG=ru_RU.UTF-8. Read here, as .NET would need ICU for it.
    internal static string LocaleTag(Func<string, string?> variable)
    {
        var locale = new[] { "LC_ALL", "LC_MESSAGES", "LANG" }.Select(variable).FirstOrDefault(value => value is { Length: > 0 }) ?? "";
        return locale.Split('.', '@')[0].Replace('_', '-');
    }

    // `preference`: a language tag, or empty for the system's own.
    public static void Load(string preference)
    {
        if (languages_.Count == 0)
        {
            ReadAll();
        }
        Tag = preference.Length > 0 && languages_.ContainsKey(preference) ? preference : SystemTag;
        english_ = languages_.GetValueOrDefault("en") ?? new();
        current_ = languages_.GetValueOrDefault(Tag) ?? english_;
    }

    // Words that name Windows have a second text, "<key>.linux".
    public static string T(string key) => Find(current_, key) ?? Find(english_, key) ?? key;

    static string? Find(Dictionary<string, string> words, string key) =>
        OperatingSystem.IsLinux() && words.TryGetValue(key + ".linux", out var own) ? own : words.GetValueOrDefault(key);

    public static string T(string key, params object[] args) => string.Format(T(key), args);

    static void ReadAll()
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("lang.")))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            Add(name["lang.".Length..^".json".Length], stream);
        }
        var folder = Path.Combine(Settings.Folder, "languages");
        if (!Directory.Exists(folder))
        {
            return;
        }
        foreach (var file in Directory.GetFiles(folder, "*.json"))
        {
            try
            {
                using var stream = File.OpenRead(file);
                Add(Path.GetFileNameWithoutExtension(file), stream);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Write("language file skipped: " + Path.GetFileName(file) + ": " + error.Message);
            }
        }
    }

    // A file from the folder over a built-in language adds to it and wins
    // where both have a key.
    static void Add(string tag, Stream stream)
    {
        var words = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
        if (languages_.TryGetValue(tag, out var known))
        {
            foreach (var (key, value) in words)
            {
                known[key] = value;
            }
        }
        else
        {
            languages_[tag] = words;
        }
    }
}
