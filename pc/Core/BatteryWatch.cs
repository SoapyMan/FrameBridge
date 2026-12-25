namespace FrameBridge;

enum BatteryState { Discharging, Charging, Full }

// The Frame's battery as the agent last reported it (BATTERY frame).
readonly record struct Battery(int Percent, BatteryState State, bool Plugged);

enum BatteryAlert
{
    Low,         // down to the percentage the user chose
    VeryLow,     // nearly empty: the second and last warning
    Full,        // charged: the cable can go
    WeakCharger, // plugged in, yet losing charge
    LeftAwake,   // the headset has been off for a while, awake and on battery
}

// Decides what is worth telling about the Frame's battery, each thing once
// until it stops being so. Knows nothing of windows or the link; the caller
// passes the time, so that the rules can be checked without waiting.
sealed class BatteryWatch
{
    // Of plugged-in charge lost before a charger counts as too weak: the
    // reading itself wavers by a percent.
    const int WeakChargerLoss = 3;
    // On the charger for this long, it is unplugged anew: a loose cable
    // doesn't repeat a warning, going away with a low battery does.
    static readonly TimeSpan Charged = TimeSpan.FromSeconds(10);
    // A link gone for longer means that the Frame slept or was off.
    static readonly TimeSpan ShortGap = TimeSpan.FromMinutes(1);

    public int LowPercent { get; set; } = 20;
    public TimeSpan AwakeLimit { get; set; } = TimeSpan.FromMinutes(10);
    public int VeryLowPercent => LowPercent > 10 ? 10 : 5;

    public Battery? Last { get; private set; }
    public DateTime LastAt { get; private set; }

    int warnedLevel_;       // 0 nothing said, 1 Low, 2 VeryLow
    int warnedAt_;          // the percentage it was said at
    DateTime? pluggedSince_;
    bool chargingSeen_;     // below full on the cable since it was plugged in
    int pluggedPeak_ = -1;  // the most charge since it was plugged in; -1 unplugged
    bool weakSaid_;
    DateTime? offSince_;    // the headset is off since then
    bool awakeSaid_;
    DateTime? lostAt_;

    public List<BatteryAlert> OnBattery(Battery battery, DateTime now)
    {
        var alerts = new List<BatteryAlert>();
        Last = battery;
        LastAt = now;

        var charged = !battery.Plugged && pluggedSince_ is { } since && now - since >= Charged;
        pluggedSince_ = battery.Plugged ? pluggedSince_ ?? now : null;
        if (charged || battery.Percent >= warnedAt_ + 2)
        {
            warnedLevel_ = 0;
        }
        if (battery.State == BatteryState.Discharging)
        {
            var level = battery.Percent <= VeryLowPercent ? 2 : battery.Percent <= LowPercent ? 1 : 0;
            if (level > warnedLevel_)
            {
                warnedLevel_ = level;
                warnedAt_ = battery.Percent;
                alerts.Add(level == 2 ? BatteryAlert.VeryLow : BatteryAlert.Low);
            }
        }

        if (!battery.Plugged)
        {
            chargingSeen_ = false;
            pluggedPeak_ = -1;
            weakSaid_ = false;
            return alerts;
        }
        var full = battery.State == BatteryState.Full || battery.Percent >= 100;
        if (full && chargingSeen_)
        {
            chargingSeen_ = false;
            alerts.Add(BatteryAlert.Full);
        }
        else if (battery.Percent <= 95)
        {
            // Not at 99: a full battery left on the cable drops a little and
            // is topped up again.
            chargingSeen_ = true;
        }
        pluggedPeak_ = Math.Max(pluggedPeak_, battery.Percent);
        if (battery.State == BatteryState.Discharging && !weakSaid_ && battery.Percent <= pluggedPeak_ - WeakChargerLoss)
        {
            weakSaid_ = true;
            alerts.Add(BatteryAlert.WeakCharger);
        }
        return alerts;
    }

    public void OnHeadset(bool worn, DateTime now)
    {
        if (lostAt_ is { } lost && now - lost > ShortGap)
        {
            offSince_ = null; // it woke up: a new stay off the head
        }
        lostAt_ = null;
        if (worn)
        {
            offSince_ = null;
            awakeSaid_ = false;
        }
        else if (offSince_ == null)
        {
            offSince_ = now;
            awakeSaid_ = false;
        }
    }

    public void OnLinkLost(DateTime now) => lostAt_ ??= now;

    // Called now and then: whether the headset has been left awake.
    public bool LeftAwake(DateTime now)
    {
        if (awakeSaid_ || lostAt_ != null || offSince_ is not { } since || now - since < AwakeLimit ||
            Last is not { State: BatteryState.Discharging, Plugged: false })
        {
            return false;
        }
        awakeSaid_ = true;
        return true;
    }
}
