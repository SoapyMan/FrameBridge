using System.ComponentModel;
using System.Diagnostics;

namespace FrameBridge;

// A command in a terminal window of its own, where it can ask the user for a
// password that we never see.
static class Terminal
{
    // What each wants before the command.
    static readonly string[][] Known =
    {
        new[] { "xdg-terminal-exec" }, // the one chosen in the desktop
        new[] { "x-terminal-emulator", "-e" }, // Debian's and Ubuntu's choice
        new[] { "konsole", "-e" }, new[] { "ptyxis", "--" }, new[] { "kgx", "--" }, new[] { "gnome-terminal", "--" },
        new[] { "xfce4-terminal", "-x" }, new[] { "mate-terminal", "-x" }, new[] { "cosmic-term", "--" }, new[] { "deepin-terminal", "-e" },
        new[] { "lxterminal", "-e" }, new[] { "qterminal", "-e" }, new[] { "tilix", "-e" }, new[] { "terminator", "-x" },
        new[] { "ghostty", "-e" }, new[] { "wezterm", "start", "--" }, new[] { "kitty" }, new[] { "alacritty", "-e" }, new[] { "foot" },
        new[] { "st", "-e" }, new[] { "urxvt", "-e" }, new[] { "xterm", "-e" },
    };

    // `chosen`: $TERMINAL, a program and perhaps its options. It comes first.
    internal static IEnumerable<string[]> Choices(string? chosen)
    {
        var words = (chosen ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return Known;
        }
        var known = Array.Find(Known, one => one[0] == Path.GetFileName(words[0]));
        return Known.Prepend(words.Concat(known?.Skip(1) ?? new[] { "-e" }).ToArray()); // what most take
    }

    static string Quoted(string word) => "'" + word.Replace("'", "'\\''") + "'";

    // Returns when the command is over or `givenUp` says so; false when no
    // terminal ran it.
    public static async Task<bool> RunAsync(string program, IEnumerable<string> arguments, Func<bool> givenUp,
                                            IEnumerable<string[]>? terminals = null, int startSeconds = 10)
    {
        // Some terminals take the command as words, others as one text: the name
        // of a script is both. And many hand the window to one that runs already
        // and end at once, so the script says itself when it begins and, by
        // going, when it is over. A command that failed stays for a moment to be
        // read. In our own folder: from /tmp programs may not be allowed to run.
        Directory.CreateDirectory(Path.GetDirectoryName(Log.Path_)!);
        var script = Path.Combine(Path.GetDirectoryName(Log.Path_)!, $"terminal-{Guid.NewGuid():N}.sh");
        var begun = script + ".begun";
        File.WriteAllText(script, "#!/bin/sh\ntrap 'rm -f \"$0\"' EXIT\ntrap 'exit 1' HUP INT TERM\n: > \"$0.begun\"\n" +
                                  string.Join(' ', arguments.Prepend(program).Select(Quoted)) + " || sleep 4\n");
        if (!OperatingSystem.IsWindows()) // the compiler doesn't know that it never is
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        try
        {
            foreach (var terminal in terminals ?? Choices(Environment.GetEnvironmentVariable("TERMINAL")))
            {
                var info = new ProcessStartInfo(terminal[0]) { UseShellExecute = false };
                foreach (var argument in terminal.Skip(1).Append(script))
                {
                    info.ArgumentList.Add(argument);
                }
                Process process;
                try
                {
                    process = Process.Start(info)!;
                }
                catch (Win32Exception)
                {
                    continue; // not here
                }
                using (process)
                {
                    var ended = 0;
                    while (File.Exists(script))
                    {
                        if (givenUp())
                        {
                            return true;
                        }
                        // It took our words for something else, or has no screen.
                        if (process.HasExited && !File.Exists(begun) && (process.ExitCode != 0 || ++ended > startSeconds * 5))
                        {
                            break;
                        }
                        await Task.Delay(200);
                    }
                }
                if (!File.Exists(script))
                {
                    return true;
                }
                Log.Write("terminal: " + Path.GetFileName(terminal[0]) + " didn't run the command");
            }
            return false;
        }
        finally
        {
            File.Delete(script);
            File.Delete(begun);
        }
    }
}
