namespace FrameBridge;

// What the settings window changes, and how: Bridge applies each change
// at once (capture, the link, the banner) and saves settings.json.
interface ISettingsActions
{
    Settings Settings { get; }
    string FrameDescription { get; }
    void SetCaptureHotkey(string hotkey);
    void SetAutoCapture(AutoCaptureMode mode);
    void SetHeadsetCapture(HeadsetCaptureMode mode);
    void SetScreenshot(ScreenshotMode mode);
    void SetScreenshotCamera(bool on);
    void SetSyncLayout(bool on);
    void SetLanguageHotkey(string value);
    void SetKeepMediaKeys(bool on);
    void SetMouseCapture(bool on);
    void SetMouseInVr(bool on);
    void SetMouseVrHotkey(string hotkey);
    void SetSensitivity(double value);
    void SetClipboardMode(ClipboardMode mode);
    void SendClipboardNow();
    void SetIndicatorMode(IndicatorMode mode);
    void SetIndicatorPosition(IndicatorPosition position);
    void SetVrBanner(bool on);
    void SetBatteryNotify(bool on);
    void SetBatteryLowPercent(int percent);
    void SetAwakeReminder(bool on);
    void SetAutoSleep(bool on);
    void SetAutoSleepMinutes(int minutes);
    void SetSoundFollowsHeadset(bool on);
    void SetUiLanguage(string tag);
    void SetAutostart(bool on);
    void OpenSetup();
    // While a hotkey field has focus, pressing the current hotkey records it
    // instead of toggling capture.
    void PauseHotkeys(bool paused);
}
