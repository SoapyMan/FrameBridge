using System.Text.Json;
using System.Text.Json.Serialization;

namespace FrameBridge;

enum ClipboardMode { Off, ToFrame, ToPc, Both }
// When a keyboard opens on the Frame: take the PC's
// keyboard (not its mouse), never, or not over a stream, where the PC's own
// keys already reach the streamed computer.
enum AutoCaptureMode { Off, ExceptStream, Always }

// %APPDATA%\FrameBridge\settings.json. Holds no secrets: ssh authenticates with
// the user's own key, as configured for OpenSSH.
sealed class Settings
{
    public string Host { get; set; } = ""; // the Frame's address; asked for when empty
    public string User { get; set; } = "steamos";
    public int Port { get; set; } = 22;
    // Empty: OpenSSH's default keys and ~/.ssh/config.
    public string IdentityFile { get; set; } = "";
    public string SshPath { get; set; } = DefaultSsh();
    public string AgentCommand { get; set; } = "~/.local/bin/framebridge-agent";
    public ClipboardMode Clipboard { get; set; } = ClipboardMode.Off;
    // Turns capture on and off: while on, every physical key goes to the Frame.
    public string CaptureHotkey { get; set; } = "Ctrl+Alt+F12";
    // Capture takes the mouse too: the PC's pointer stays put and moves,
    // clicks and scrolls the Frame's pointer (Desktop mode, streams, 2D apps).
    public bool CaptureMouse { get; set; } = true;
    // Multiplies mouse movement sent to the Frame, whose compositor adds its
    // own acceleration to Windows'.
    public double MouseSensitivity { get; set; } = 1.0;
    public AutoCaptureMode AutoCapture { get; set; } = AutoCaptureMode.ExceptStream;
    // Switches language while capturing, through the layouts installed in
    // Windows: alt+shift, ctrl+shift, win+space, ctrl+space or none.
    public string LanguageHotkey { get; set; } = "alt+shift";
    // Types the Windows layout's language on the Frame by switching its
    // keyboard layout; off leaves the Frame's layout alone.
    public bool SyncLayout { get; set; } = true;
    // The interface's language tag (Languages\*.json); empty for Windows'.
    public string UiLanguage { get; set; } = "";
    // Volume and media keys keep working on the PC even while capturing.
    public bool KeepMediaKeysOnPc { get; set; } = true;
    // How to show that the keyboard types into the Frame: a banner on the
    // screen, a Windows notification, or nothing but the orange tray icon.
    public IndicatorMode CaptureIndicator { get; set; } = IndicatorMode.Overlay;
    public IndicatorPosition IndicatorPosition { get; set; } = IndicatorPosition.TopCenter;

    [JsonIgnore]
    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FrameBridge");
    [JsonIgnore]
    public static string FilePath => Path.Combine(Folder, "settings.json");

    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    static string DefaultSsh()
    {
        var system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                                  "OpenSSH", "ssh.exe");
        return File.Exists(system) ? system : "ssh";
    }

    // FrameBridge was FK Remote: its settings carry over once, the old
    // agent's name replaced by the new one. The old folder stays.
    static void MigrateFromFkRemote()
    {
        var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                               "FkRemote", "settings.json");
        if (File.Exists(FilePath) || !File.Exists(old))
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, File.ReadAllText(old).Replace("fk-remote-agent", "framebridge-agent"));
            Log.Write("settings carried over from FK Remote");
        }
        catch (Exception error)
        {
            Log.Write("FK Remote settings not carried over: " + error.Message);
        }
    }

    public static Settings Load()
    {
        MigrateFromFkRemote();
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Options)
                       ?? new Settings();
            }
        }
        catch (Exception error)
        {
            Log.Write("settings.json unreadable, using defaults: " + error.Message);
        }
        var settings = new Settings();
        settings.Save();
        return settings;
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, Options));
        File.Move(temporary, FilePath, true);
    }

    public static string ModeName(ClipboardMode mode) => mode switch
    {
        ClipboardMode.ToFrame => "to-frame",
        ClipboardMode.ToPc => "to-pc",
        ClipboardMode.Both => "both",
        _ => "off",
    };
}

// %LOCALAPPDATA%\FrameBridge\framebridge.log: connection events only, never keys
// or clipboard contents.
static class Log
{
    static readonly object Gate = new();
    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrameBridge",
        "framebridge.log");

    public static string Path_ => FilePath;

    public static void Write(string line)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 512 * 1024)
                {
                    File.Move(FilePath, FilePath + ".old", true);
                }
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}\n");
            }
            catch (IOException)
            {
            }
        }
    }
}
