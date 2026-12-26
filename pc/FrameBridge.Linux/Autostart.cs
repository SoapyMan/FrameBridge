namespace FrameBridge;

// Starts FrameBridge at sign-in, as desktops do by a file in ~/.config/autostart.
static class Autostart
{
    static string FilePath => Path.Combine(Path.GetDirectoryName(Settings.Folder)!, "autostart", "framebridge.desktop");

    // Desktops turn an entry off by these lines too, instead of deleting it.
    public static bool Enabled
    {
        get
        {
            try
            {
                return !File.ReadLines(FilePath).Any(line => line.Trim() is "Hidden=true" or "X-GNOME-Autostart-enabled=false");
            }
            catch (IOException)
            {
                return false; // no such file
            }
        }
    }

    public static void Set(bool on)
    {
        if (on)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, Entry(Path.Combine(AppContext.BaseDirectory, "FrameBridge")));
        }
        else
        {
            File.Delete(FilePath);
        }
    }

    internal static string Entry(string program) =>
        "[Desktop Entry]\nType=Application\nName=FrameBridge\nIcon=framebridge\nTerminal=false\nExec=" + Quoted(program) + "\n";

    // Quoted for Exec, where % starts a code, and then as every value there,
    // which doubles the backslashes.
    static string Quoted(string program)
    {
        var text = program.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$").Replace("%", "%%");
        return "\"" + text.Replace("\\", "\\\\") + "\"";
    }
}
