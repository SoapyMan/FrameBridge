using System.Diagnostics;

namespace FrameBridge;

// FrameBridge.exe --remove-from-frame, run by the uninstaller when the user
// agrees: takes the agent and the SteamVR driver off the Frame, and this PC's
// framebridge key out of its authorized_keys, then deletes that key here.
// Exit codes: 0 removed, 1 the Frame couldn't be reached, 2 no Frame set up.
static class FrameRemoval
{
    // Run on the Frame. vrpathreg is looked for where AppRun looks; the key
    // line is filtered into a new file and renamed over the old one, so a
    // failure halfway leaves authorized_keys as it was.
    const string Script =
        "systemctl --user --quiet disable --now framebridge-battery.service 2>/dev/null; " +
        "rm -f \"$HOME/.config/systemd/user/framebridge-battery.service\"; systemctl --user daemon-reload; " +
        "for t in /opt/steamvr/bin/vrpathreg.sh \"$HOME/.local/share/Steam/steamapps/common/SteamVR/bin/vrpathreg.sh\"; do " +
        "if [ -x \"$t\" ]; then \"$t\" removedriver \"$HOME/.local/share/framebridge/driver/framebridge\" >/dev/null 2>&1; break; fi; done; " +
        "rm -rf \"$HOME/.local/share/framebridge\" \"$HOME/.local/bin/framebridge-agent\"; " +
        "k=\"$HOME/.ssh/authorized_keys\"; " +
        "if [ -n \"$KEY\" ] && [ -f \"$k\" ]; then { grep -vxF \"$KEY\" \"$k\" || true; } > \"$k.fb\" && chmod 600 \"$k.fb\" && mv -f \"$k.fb\" \"$k\"; fi";

    public static int Run()
    {
        var settings = Settings.Exists ? Settings.Load() : null;
        if (settings == null || string.IsNullOrWhiteSpace(settings.Host))
        {
            return 2;
        }
        var key = settings.IdentityFile;
        var publicKey = key.Length > 0 && File.Exists(key + ".pub") ? File.ReadAllText(key + ".pub").Trim() : "";
        var host = AgentLink.Locate(settings);
        var arguments = new List<string> { "-T", "-o", "BatchMode=yes", "-o", "ConnectTimeout=8", "-p", settings.Port.ToString() };
        arguments.AddRange(settings.HostKeyOptions());
        if (key.Length > 0)
        {
            arguments.AddRange(new[] { "-i", key });
        }
        arguments.Add("--");
        arguments.Add($"{settings.User}@{host}");
        // The key travels quoted inside the command: it is base64 and a
        // comment we wrote, with no quote in it.
        arguments.Add("KEY='" + publicKey.Replace("'", "") + "'; " + Script);
        var info = new ProcessStartInfo(settings.SshPath) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info);
        if (process == null || !process.WaitForExit(30000) || process.ExitCode != 0)
        {
            Log.Write("removal from the Frame failed");
            return 1;
        }
        Log.Write("removed from the Frame");
        // Only a key FrameBridge made: one the user pointed it at is theirs.
        if (publicKey.Length > 0 && Path.GetFileName(key) == "framebridge_rsa")
        {
            File.Delete(key);
            File.Delete(key + ".pub");
        }
        return 0;
    }
}
