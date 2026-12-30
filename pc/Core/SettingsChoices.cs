using System.Globalization;

namespace FrameBridge;

// What the settings windows offer in their lists, and by which words.
static class SettingsChoices
{
    public static readonly (AutoCaptureMode Mode, string Key)[] AutoModes =
    {
        (AutoCaptureMode.ExceptStream, "menu.auto.except_stream"),
        (AutoCaptureMode.Always, "menu.auto.always"),
        (AutoCaptureMode.Off, "menu.auto.off"),
    };
    public static readonly (HeadsetCaptureMode Mode, string Key)[] HeadsetModes =
    {
        (HeadsetCaptureMode.Off, "settings.headset.off"),
        (HeadsetCaptureMode.ControllersOff, "settings.headset.controllers_off"),
        (HeadsetCaptureMode.Always, "settings.headset.always"),
    };
    public static readonly (ScreenshotMode Mode, string Key)[] ScreenshotModes =
    {
        (ScreenshotMode.Clipboard, "settings.screenshot.clipboard"),
        (ScreenshotMode.File, "settings.screenshot.file"),
        (ScreenshotMode.Both, "settings.screenshot.both"),
        (ScreenshotMode.Off, "settings.screenshot.off"),
    };
    // The sliders' steps: percent, 10 to 50, and minutes, 5 to 60.
    public const int BatteryStep = 5;
    public const int SleepStep = 5;
    public static readonly string[] LanguageHotkeys = { "alt+shift", "ctrl+shift", "win+space", "ctrl+space", "none" };
    public static readonly (ClipboardMode Mode, string Key)[] ClipboardModes =
    {
        (ClipboardMode.Both, "menu.clipboard.both"),
        (ClipboardMode.ToFrame, "menu.clipboard.to_frame"),
        (ClipboardMode.ToPc, "menu.clipboard.to_pc"),
        (ClipboardMode.Off, "menu.clipboard.off"),
    };
    public static readonly (IndicatorMode Mode, string Key)[] IndicatorModes =
    {
        (IndicatorMode.Overlay, "menu.indicator.overlay"),
        (IndicatorMode.Notification, "menu.indicator.notification"),
        (IndicatorMode.Off, "menu.indicator.off"),
    };
    public static readonly (IndicatorPosition Position, string Key)[] Positions =
    {
        (IndicatorPosition.TopCenter, "settings.position.top_center"),
        (IndicatorPosition.BottomCenter, "settings.position.bottom_center"),
        (IndicatorPosition.TopRight, "settings.position.top_right"),
        (IndicatorPosition.BottomRight, "settings.position.bottom_right"),
    };

    // "alt+shift" as the lists show it.
    public static string HotkeyName(string value) =>
        string.Join("+", value.Split('+').Select(part => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(part)));
}

// For --settings-preview: the window over settings that are changed only in
// memory.
sealed class PreviewSettingsActions : ISettingsActions
{
    public PreviewSettingsActions(Settings settings) => Settings = settings;
    public Settings Settings { get; }
    // As the program would: what depends on the change may show differently.
    public event Action? Changed;
    void Set(Action change)
    {
        change();
        Changed?.Invoke();
    }

    public string FrameDescription => $"{Settings.FrameName} ({Settings.Host})";
    public void SetCaptureHotkey(string hotkey) => Set(() => Settings.CaptureHotkey = hotkey);
    public void SetAutoCapture(AutoCaptureMode mode) => Set(() => Settings.AutoCapture = mode);
    public void SetHeadsetCapture(HeadsetCaptureMode mode) => Set(() => Settings.HeadsetCapture = mode);
    public void SetScreenshot(ScreenshotMode mode) => Set(() => Settings.Screenshot = mode);
    public void SetScreenshotCamera(bool on) => Set(() => Settings.ScreenshotCamera = on);
    public void SetSyncLayout(bool on) => Set(() => Settings.SyncLayout = on);
    public void SetLanguageHotkey(string value) => Set(() => Settings.LanguageHotkey = value);
    public void SetKeepMediaKeys(bool on) => Set(() => Settings.KeepMediaKeysOnPc = on);
    public void SetMouseCapture(bool on) => Set(() => Settings.CaptureMouse = on);
    public void SetMouseInVr(bool on) => Set(() => Settings.MouseInVr = on);
    public void SetMouseVrHotkey(string hotkey) => Set(() => Settings.MouseVrHotkey = hotkey);
    public void SetSensitivity(double value) => Set(() => Settings.MouseSensitivity = value);
    public void SetClipboardMode(ClipboardMode mode) => Set(() => Settings.Clipboard = mode);
    public void SendClipboardNow() { }
    public void SetIndicatorMode(IndicatorMode mode) => Set(() => Settings.CaptureIndicator = mode);
    public void SetIndicatorPosition(IndicatorPosition position) => Set(() => Settings.IndicatorPosition = position);
    public void SetVrBanner(bool on) => Set(() => Settings.VrBanner = on);
    public void SetBatteryNotify(bool on) => Set(() => Settings.BatteryNotify = on);
    public void SetBatteryLowPercent(int percent) => Set(() => Settings.BatteryLowPercent = percent);
    public void SetAwakeReminder(bool on) => Set(() => Settings.AwakeReminder = on);
    public void SetAutoSleep(bool on) => Set(() => Settings.AutoSleep = on);
    public void SetAutoSleepMinutes(int minutes) => Set(() => Settings.AutoSleepMinutes = minutes);
    public void SetSoundFollowsHeadset(bool on) => Set(() => Settings.SoundFollowsHeadset = on);
    public void SetUiLanguage(string tag) => Set(() => Settings.UiLanguage = tag);
    public void SetAutostart(bool on) { }
    public void OpenSetup() { }
    public void PauseHotkeys(bool paused) { }
}
