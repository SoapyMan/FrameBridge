namespace FrameBridge;

// Which sounds a default device is for. Numbered as Windows' ERole.
enum SoundRole { Console, Multimedia, Communications }

// The PC's sound outputs, by the platform's own ids. UI thread only.
interface ISoundOutputs
{
    // Null when there is none, or it can't be told.
    string? Default(SoundRole role);
    bool SetDefault(SoundRole role, string id);
    // Plugged in and enabled.
    bool Usable(string id);
    // The one SteamVR sends to the headset.
    bool IsHeadset(string id);
    // SteamVR runs on this PC. It makes the headset's output the default when
    // it starts, and puts the earlier one back when it ends.
    bool SteamVrRuns { get; }
}

// Sound goes back to the PC's own output while the headset is off, and to the
// headset when it goes on again. Whatever the user chose meanwhile stays.
sealed class HeadsetSound
{
    static readonly SoundRole[] Roles = Enum.GetValues<SoundRole>();

    readonly ISoundOutputs outputs_;
    readonly Dictionary<SoundRole, string> own_; // last seen default that wasn't the headset
    readonly Action save_;
    readonly Dictionary<SoundRole, (string Headset, string Own)> moved_ = new();

    // `own` is kept between runs: FrameBridge may start after SteamVR has
    // already replaced the default. `save` is called when it has changed.
    public HeadsetSound(ISoundOutputs outputs, Dictionary<SoundRole, string> own, Action save) =>
        (outputs_, own_, save_) = (outputs, own, save);

    // Now and then, to know the PC's own output before SteamVR replaces it.
    public void Observe()
    {
        var changed = false;
        foreach (var role in Roles)
        {
            if (outputs_.Default(role) is { } id && !outputs_.IsHeadset(id) && own_.GetValueOrDefault(role) != id)
            {
                own_[role] = id;
                changed = true;
            }
        }
        if (changed)
        {
            save_();
        }
    }

    public void HeadsetWentOff()
    {
        Observe();
        moved_.Clear();
        if (!outputs_.SteamVrRuns)
        {
            return;
        }
        foreach (var role in Roles)
        {
            if (outputs_.Default(role) is not { } headset || !outputs_.IsHeadset(headset))
            {
                continue;
            }
            // Unknown when none was seen yet, as for a role that was the
            // headset's all along: then it is left alone.
            if (!own_.TryGetValue(role, out var own) || !outputs_.Usable(own))
            {
                Log.Write($"sound ({role}): the PC's own output isn't known or is gone");
                continue;
            }
            if (outputs_.SetDefault(role, own))
            {
                moved_[role] = (headset, own);
                Log.Write($"sound ({role}): to the PC");
            }
        }
    }

    public void HeadsetWentOn()
    {
        foreach (var (role, (headset, own)) in moved_)
        {
            // Another output by now is the user's choice, unless ours was
            // unplugged and Windows chose.
            var untouched = outputs_.Default(role) == own || !outputs_.Usable(own);
            if (untouched && outputs_.SteamVrRuns && outputs_.Usable(headset) && outputs_.SetDefault(role, headset))
            {
                Log.Write($"sound ({role}): to the headset");
            }
        }
        moved_.Clear();
    }

    // Switched off in the settings: the sound stays where it is.
    public void Forget() => moved_.Clear();
}
