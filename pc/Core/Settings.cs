using System.Text.Json;
using System.Text.Json.Serialization;

namespace FrameBridge;

enum ClipboardMode { Off, ToFrame, ToPc, Both }
// When a keyboard opens on the Frame: take the PC's
// keyboard (not its mouse), never, or not over a stream, where the PC's own
// keys already reach the streamed computer.
enum AutoCaptureMode { Off, ExceptStream, Always }
// When the headset goes on: take the keyboard and mouse as the hotkey does,
// never, always, or only while no controller is on.
enum HeadsetCaptureMode { Off, ControllersOff, Always }

// What Print Screen does while capturing: takes a picture of what the wearer
// sees, for the clipboard, a file or both, or goes to the Frame as a key.
enum ScreenshotMode { Off, Clipboard, File, Both }

// Where capture shows on the PC's screen: a banner of ours, a notification of
// the system's, or only the tray icon.
enum IndicatorMode { Overlay, Notification, Off }
enum IndicatorPosition { TopCenter, BottomCenter, TopRight, BottomRight }

// %APPDATA%\FrameBridge\settings.json (~/.config/FrameBridge on Linux). Holds no secrets: ssh authenticates with
// the user's own key, as configured for OpenSSH.
sealed class Settings
{
    public string Host { get; set; } = ""; // the Frame's address; asked for when empty
    // The Frame's name on the network, as "Find" saw it: each connection looks
    // for it first and follows it to a new address. Empty for an address the
    // user typed, which is used as it is.
    public string FrameName { get; set; } = "";
    public string User { get; set; } = "steamos";
    public int Port { get; set; } = 22;
    // Empty: OpenSSH's default keys and ~/.ssh/config.
    public string IdentityFile { get; set; } = "";
    public string SshPath { get; set; } = DefaultSsh();
    public string AgentCommand { get; set; } = "~/.local/bin/framebridge-agent";
    public ClipboardMode Clipboard { get; set; } = ClipboardMode.Both;
    // Turns capture on and off: while on, every physical key goes to the Frame.
    public string CaptureHotkey { get; set; } = DefaultCaptureHotkey;
    // Capture takes the mouse too: the PC's pointer stays put and moves,
    // clicks and scrolls the Frame's pointer (Desktop mode, streams, 2D apps).
    public bool CaptureMouse { get; set; } = true;
    // Multiplies mouse movement sent to the Frame, whose compositor adds its
    // own acceleration to Windows'.
    public double MouseSensitivity { get; set; } = 1.0;
    // The mouse aims a laser at the SteamVR dashboard and overlays, where
    // FrameBridge's SteamVR driver is installed; off, it moves the system
    // pointer as without the driver. Each capture of the mouse turns it on.
    public bool MouseInVr { get; set; } = true;
    // Turns Mouse in VR on and off, capturing or not; empty for none.
    public string MouseVrHotkey { get; set; } = DefaultMouseVrHotkey;
    public static string MouseName(bool inVr) => inVr ? "laser" : "pointer";
    public AutoCaptureMode AutoCapture { get; set; } = AutoCaptureMode.ExceptStream;
    public HeadsetCaptureMode HeadsetCapture { get; set; } = HeadsetCaptureMode.Off;
    public ScreenshotMode Screenshot { get; set; } = ScreenshotMode.Clipboard;
    // The room the headset's cameras show behind the windows is in the
    // picture; Shift+Print Screen takes the other kind.
    public bool ScreenshotCamera { get; set; } = true;
    // Where the files go; empty for Pictures\FrameBridge.
    public string ScreenshotFolder { get; set; } = "";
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
    // Windows notifications about the Frame's battery: at this percentage and
    // once more when nearly empty, when charged, and when a charger is too weak.
    public bool BatteryNotify { get; set; } = true;
    public int BatteryLowPercent { get; set; } = 20;
    // Says once that the headset, off for this long, is awake and on battery.
    public bool AwakeReminder { get; set; } = true;
    public int AwakeReminderMinutes { get; set; } = 10;
    // The Frame goes to sleep by itself, also without this PC, once the
    // headset has been off and on battery for so long.
    public bool AutoSleep { get; set; } = true;
    public int AutoSleepMinutes { get; set; } = 15;
    // With that on, only a Frame that didn't is worth reminding of.
    [System.Text.Json.Serialization.JsonIgnore]
    public int AwakeAfterMinutes => AutoSleep ? AutoSleepMinutes + 5 : Math.Max(1, AwakeReminderMinutes);
    // The capture banner in the headset too, below the wearer's gaze.
    public bool VrBanner { get; set; } = true;
    // While SteamVR plays in the headset: sound comes back to the PC's own
    // output when the headset goes off, and returns with it. Windows only.
    public bool SoundFollowsHeadset { get; set; }
    // Where it comes back to, noted by FrameBridge itself: Windows' ids.
    public Dictionary<SoundRole, string> SoundOutputs { get; set; } = new();

    // Linux switches to another text console on Ctrl+Alt+F1…F12.
    [JsonIgnore]
    public static string DefaultCaptureHotkey => OperatingSystem.IsLinux() ? "Ctrl+Super+F" : "Ctrl+Alt+F12";
    [JsonIgnore]
    public static string DefaultMouseVrHotkey => OperatingSystem.IsLinux() ? "Ctrl+Super+M" : "Ctrl+Alt+F11";

    // DoNotVerify: on Linux a folder that isn't there yet would be "".
    [JsonIgnore]
    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "FrameBridge");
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

    [JsonIgnore]
    public static bool Exists => File.Exists(FilePath);

    public static Settings Load()
    {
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

    // Options every ssh and scp to the Frame shares. With a name, the Frame's
    // host key is remembered under it rather than under its address, so a new
    // address from the router is no new host to ssh. accept-new trusts a host
    // seen for the first time only; a changed key still fails.
    public List<string> HostKeyOptions()
    {
        var options = new List<string>
        {
            "-o", "StrictHostKeyChecking=accept-new",
            // The Frame gets nothing of this PC's, whatever ~/.ssh/config says.
            "-o", "ForwardAgent=no", "-o", "ForwardX11=no",
        };
        if (FrameDiscovery.IsName(FrameName))
        {
            options.AddRange(new[] { "-o", "HostKeyAlias=framebridge-" + FrameName, "-o", "CheckHostIP=no" });
        }
        return options;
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
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "FrameBridge",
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
