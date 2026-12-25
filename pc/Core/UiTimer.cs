namespace FrameBridge;

// Ticks on the UI thread, like a window toolkit's timer but without one.
// Everything is called on that thread. A tick already on its way when Stop()
// or Start() is called is dropped.
sealed class UiTimer : IDisposable
{
    readonly SynchronizationContext ui_;
    readonly TimeSpan interval_;
    readonly Action tick_;
    Timer? timer_;

    public UiTimer(SynchronizationContext ui, TimeSpan interval, Action tick)
    {
        ui_ = ui;
        interval_ = interval;
        tick_ = tick;
    }

    public void Start()
    {
        Stop();
        Timer? started = null;
        started = new Timer(_ => ui_.Post(_ =>
        {
            if (timer_ != null && timer_ == started)
            {
                tick_();
            }
        }, null));
        timer_ = started;
        started.Change(interval_, interval_);
    }

    public void Stop()
    {
        timer_?.Dispose();
        timer_ = null;
    }

    public void Dispose() => Stop();
}
