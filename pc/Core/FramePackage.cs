namespace FrameBridge;

// The Frame package next to the program: frame/FrameBridge-<version>-aarch64.AppImage.
static class FramePackage
{
    const string Prefix = "FrameBridge-", Suffix = "-aarch64.AppImage";

    static string Folder => System.IO.Path.Combine(AppContext.BaseDirectory, "frame");

    public static string? Path =>
        Directory.Exists(Folder)
            ? Directory.GetFiles(Folder, Prefix + "*" + Suffix).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

    // The version in the package's name.
    public static Version? Version
    {
        get
        {
            var name = Path is { } path ? System.IO.Path.GetFileName(path) : null;
            return name != null && System.Version.TryParse(name[Prefix.Length..^Suffix.Length], out var version) ? version : null;
        }
    }
}
