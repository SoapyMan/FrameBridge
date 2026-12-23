namespace FrameBridge;

// Keeps a picture from the headset as the settings say: a PNG file, the PC's
// clipboard, or both. Never sent back to the Frame: clipboard sync is text only.
static class Screenshots
{
    public static string Folder(Settings settings) =>
        settings.ScreenshotFolder.Length > 0
            ? Environment.ExpandEnvironmentVariables(settings.ScreenshotFolder)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "FrameBridge");

    // On the UI thread. False when any of it failed.
    public static bool Keep(byte[] png, Settings settings)
    {
        var kept = true;
        if (settings.Screenshot is ScreenshotMode.File or ScreenshotMode.Both)
        {
            try
            {
                var folder = Folder(settings);
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, $"Frame {DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}.png"), png);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
                                              or NotSupportedException)
            {
                Log.Write("screenshot not saved: " + error.Message);
                kept = false;
            }
        }
        if (settings.Screenshot is ScreenshotMode.Clipboard or ScreenshotMode.Both)
        {
            try
            {
                using var stream = new MemoryStream(png);
                using var picture = new Bitmap(stream);
                var data = new DataObject();
                data.SetImage(picture);
                data.SetData("PNG", false, stream); // as it came, for programs that take it
                Clipboard.SetDataObject(data, true, 5, 50);
            }
            catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or ArgumentException)
            {
                Log.Write("screenshot not on the clipboard: " + error.Message);
                kept = false;
            }
        }
        return kept;
    }
}
