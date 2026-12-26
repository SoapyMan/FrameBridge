using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace FrameBridge;

// The desktop's clipboard, through framebridge-clipboard next to this program
// (pc/linux-clipboard; its source tells the messages). It is started again
// when it ends, as when the desktop's server restarts.
sealed class ClipboardHelper : IClipboard
{
    const int MaxMessage = 1024 * 1024;

    readonly SynchronizationContext ui_;
    readonly CancellationTokenSource stop_ = new();
    readonly object gate_ = new();
    readonly Thread thread_;
    Process? helper_;
    bool watching_;

    public event Action? Changed;
    // Copies marked as passwords the helper keeps to itself.
    public ClipboardPrivacy Privacy => ClipboardPrivacy.None;
    public string? Text { get; private set; }

    public ClipboardHelper(SynchronizationContext ui)
    {
        ui_ = ui;
        thread_ = new Thread(Run) { IsBackground = true, Name = "clipboard" };
        thread_.Start();
    }

    public bool Watching
    {
        set
        {
            lock (gate_)
            {
                watching_ = value;
                Send('W', new[] { value ? (byte)1 : (byte)0 });
            }
        }
    }

    public bool SetText(string text) => Send('T', Encoding.UTF8.GetBytes(text));
    public bool SetPicture(byte[] png) => Send('P', png);

    bool Send(char type, byte[] content)
    {
        var header = new byte[5];
        header[0] = (byte)type;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1), content.Length);
        lock (gate_)
        {
            if (helper_ == null)
            {
                return false;
            }
            try
            {
                var pipe = helper_.StandardInput.BaseStream;
                pipe.Write(header);
                pipe.Write(content);
                pipe.Flush();
                return true;
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
                return false; // Run() notices the end too
            }
        }
    }

    void Run()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "framebridge-clipboard");
        var told = "";
        while (!stop_.IsCancellationRequested)
        {
            var end = "framebridge-clipboard isn't there";
            try
            {
                using var helper = Process.Start(new ProcessStartInfo(path)
                {
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                })!;
                helper.ErrorDataReceived += (_, _) => { }; // the agent's messages: not of this side
                helper.BeginErrorReadLine();
                lock (gate_)
                {
                    helper_ = helper;
                    Send('W', new[] { watching_ ? (byte)1 : (byte)0 });
                }
                Listen(helper.StandardOutput.BaseStream, ref told);
                lock (gate_)
                {
                    helper_ = null;
                    helper.StandardInput.Close();
                }
                if (!helper.WaitForExit(1000))
                {
                    helper.Kill();
                    helper.WaitForExit();
                }
                end = helper.ExitCode == 2 ? "this desktop lets no program watch it" : "the helper ended, " + helper.ExitCode;
            }
            catch (Exception error) when (error is Win32Exception or IOException)
            {
                lock (gate_)
                {
                    helper_ = null;
                }
            }
            if (!stop_.IsCancellationRequested && end != told)
            {
                told = end;
                Log.Write("clipboard: " + end);
            }
            stop_.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
        }
    }

    void Listen(Stream pipe, ref string told)
    {
        var header = new byte[5];
        while (pipe.ReadAtLeast(header, header.Length, false) == header.Length)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
            if (size < 0 || size > MaxMessage)
            {
                return;
            }
            var content = new byte[size];
            if (pipe.ReadAtLeast(content, size, false) != size)
            {
                return;
            }
            var text = Encoding.UTF8.GetString(content);
            if (header[0] == 'S')
            {
                told = "";
                Log.Write("clipboard: " + text);
            }
            else if (header[0] == 'T')
            {
                ui_.Post(_ =>
                {
                    Text = text;
                    Changed?.Invoke();
                }, null);
            }
        }
    }

    public void Dispose()
    {
        stop_.Cancel();
        lock (gate_)
        {
            try
            {
                helper_?.StandardInput.Close(); // it ends with that
            }
            catch (IOException)
            {
                // It has already.
            }
        }
        thread_.Join(1500);
    }
}
