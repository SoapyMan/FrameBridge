using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace FrameBridge;

// The layouts of KDE Plasma, which it lists and switches over D-Bus. Asked
// with busctl, a part of systemd; on another desktop nobody answers, and the
// Frame keeps its own layout.
sealed class KdeLayouts : ILayouts
{
    static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(500); // the UI thread waits

    IReadOnlyList<KeyboardLayout> installed_ = Array.Empty<KeyboardLayout>();
    bool told_;

    static string ConfigFolder =>
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);

    // As they were when Current() was asked last, at the start of capture.
    public IReadOnlyList<KeyboardLayout> Installed() => installed_;

    public KeyboardLayout? Current()
    {
        using var list = Call("getLayoutsList");
        using var current = Call("getLayout");
        var until = DateTime.UtcNow + Patience;
        try
        {
            installed_ = ParseList(Answer(list, until), Read("kxkbrc"));
            var index = ParseIndex(Answer(current, until));
            return index < installed_.Count ? installed_[index] : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or KeyNotFoundException
                                          or IndexOutOfRangeException)
        {
            installed_ = Array.Empty<KeyboardLayout>();
            if (!told_)
            {
                told_ = true;
                Log.Write("layouts: KDE doesn't tell them, the Frame keeps its own");
            }
            return null;
        }
    }

    public void Activate(KeyboardLayout layout) => Call("setLayout", "u", layout.Id.ToString())?.Dispose();

    // How the user switches languages in KDE, for KeyRouter; null when KDE
    // has no such keys or KeyRouter doesn't know them.
    public static string? Hotkey() => ParseHotkey(Read("kglobalshortcutsrc"), Read("kxkbrc"));

    static Process? Call(string method, params string[] arguments)
    {
        var start = new ProcessStartInfo("busctl") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "--user", "--json=short", "--auto-start=no", "call", "org.kde.keyboard", "/Layouts",
                                         "org.kde.KeyboardLayouts", method }.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }
        try
        {
            return Process.Start(start);
        }
        catch (Win32Exception)
        {
            return null; // no busctl
        }
    }

    // A few hundred bytes: they fit the pipe, so waiting first is safe.
    static string Answer(Process? call, DateTime until)
    {
        var left = until - DateTime.UtcNow;
        if (call == null || !call.WaitForExit(Math.Max(0, (int)left.TotalMilliseconds)) || call.ExitCode != 0)
        {
            throw new InvalidOperationException("no answer");
        }
        return call.StandardOutput.ReadToEnd();
    }

    static string Read(string file)
    {
        try
        {
            return File.ReadAllText(Path.Combine(ConfigFolder, file));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    // {"type":"a(sss)","data":[[["us","","English (US)"],["ru","","Russian"]]]}:
    // XKB's name, the label the user gave it, the long name. The variant is
    // only in kxkbrc, where the user chose layouts of their own.
    internal static IReadOnlyList<KeyboardLayout> ParseList(string answer, string kxkbrc)
    {
        var names = Value(kxkbrc, "Layout", "LayoutList").Split(',');
        var variants = Value(kxkbrc, "Layout", "VariantList").Split(',');
        var layouts = new List<KeyboardLayout>();
        using var json = JsonDocument.Parse(answer);
        foreach (var entry in json.RootElement.GetProperty("data")[0].EnumerateArray())
        {
            var at = layouts.Count;
            var name = entry[0].GetString() ?? "";
            var label = entry[1].GetString() ?? "";
            var variant = at < names.Length && at < variants.Length && names[at] == name ? variants[at] : "";
            layouts.Add(new KeyboardLayout(at, variant.Length > 0 ? $"{name}({variant})" : name,
                                           (label.Length > 0 ? label : name).ToUpperInvariant()));
        }
        return layouts;
    }

    internal static int ParseIndex(string answer)
    {
        using var json = JsonDocument.Parse(answer);
        return json.RootElement.GetProperty("data")[0].GetInt32();
    }

    internal static string? ParseHotkey(string shortcuts, string kxkbrc)
    {
        // "Ctrl+Shift\tMeta+Space,Meta+Alt+K,Switch to Next…": the keys now
        // (a tab, written as \t, between several), the default, the name.
        var keys = Value(shortcuts, "KDE Keyboard Layout Switcher", "Switch to Next Keyboard Layout").Split(',')[0];
        foreach (var one in keys.Split("\\t"))
        {
            var parts = one.ToLowerInvariant().Split('+');
            Array.Sort(parts, StringComparer.Ordinal);
            var known = string.Join('+', parts) switch
            {
                "alt+shift" => "alt+shift",
                "ctrl+shift" => "ctrl+shift",
                "meta+space" => "win+space",
                "ctrl+space" => "ctrl+space",
                _ => null,
            };
            if (known != null)
            {
                return known;
            }
        }
        // Or XKB switches by itself.
        foreach (var option in Value(kxkbrc, "Layout", "Options").Split(','))
        {
            switch (option)
            {
            case "grp:alt_shift_toggle" or "grp:lalt_lshift_toggle":
                return "alt+shift";
            case "grp:ctrl_shift_toggle" or "grp:lctrl_lshift_toggle":
                return "ctrl+shift";
            case "grp:win_space_toggle":
                return "win+space";
            case "grp:ctrl_space_toggle":
                return "ctrl+space";
            }
        }
        return null;
    }

    // From KDE's "[group]", "key=value" files; "" when there is none.
    static string Value(string file, string group, string key)
    {
        var inside = false;
        foreach (var line in file.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('['))
            {
                inside = line == "[" + group + "]";
            }
            else if (inside && line.StartsWith(key + "=", StringComparison.Ordinal))
            {
                return line[(key.Length + 1)..];
            }
        }
        return "";
    }
}
