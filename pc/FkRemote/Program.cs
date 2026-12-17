namespace FkRemote;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var single = new Mutex(true, @"Local\FkRemote.SingleInstance", out var first);
        if (!first)
        {
            return; // already running in the tray
        }
        ApplicationConfiguration.Initialize();
        // Events from the link and the hook are posted to this thread.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Log.Write("FK Remote started");
        Application.Run(new TrayApp());
        Log.Write("FK Remote stopped");
    }
}
