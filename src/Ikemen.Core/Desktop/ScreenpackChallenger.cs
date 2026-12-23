// Challenger Info defaults from the pinned Ikemen GO defaultMotif.ini.
using System;

namespace Ikemen.Core;

/// <summary>The configured policy and presentation clock for a local Arcade challenge.</summary>
public sealed record ScreenpackChallenger(bool Enabled, bool ExplicitlyDisabled, string TriggerKeys,
    int DisplayTicks, int PauseTick, int SoundTick, ScreenpackTitleFades Fades)
{
    public static ScreenpackChallenger Load(DesktopStartupPlan startup)
    {
        const string section = "Challenger Info";
        var fields = new ScreenpackMenuStyle.Settings(null, startup.Motif, section, startup.Language);
        var fades = ScreenpackTitleFades.Load(startup.Motif, startup.Language, section, defaultTime: 0);
        var leave = fades.Leave with { Time = fields.Integer("fadeout.time", 64) };
        string? enabled = fields.Value("enabled");
        return new(fields.Flag("enabled"),
            enabled?.Trim() is "0" or "f" or "F" or "false" or "False" or "FALSE",
            fields.Value("key") ?? "s", fields.Integer("time", 0), fields.Integer("pause.time", 0),
            fields.Integer("snd.time", 0), fades with { Leave = leave });
    }

    /// <summary>Returns the winning zero-based command slot, or null when no request is accepted.</summary>
    /// <remarks>Controllers are physical identities in command-list order. Duplicate identities do not
    /// count as challengers. A matching key on the lead blocks lower-priority matches, as in buttonController.</remarks>
    public int? FindRequester(ReadOnlySpan<int> controllerIdentities, Func<int, string, bool> isPressed,
        bool localArcadeEligible, bool attractMode, int credits)
    {
        ArgumentNullException.ThrowIfNull(isPressed);
        if (!Enabled || !localArcadeEligible || controllerIdentities.IsEmpty || attractMode && credits == 0)
            return null;
        foreach (string key in TriggerKeys.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            for (int slot = 0; slot < controllerIdentities.Length; slot++)
            {
                if (!isPressed(slot, key)) continue;
                return controllerIdentities[slot] == controllerIdentities[0] ? null : slot;
            }
        }
        return null;
    }

    /// <summary>Evaluates the motif using its own tick, not the paused battle clock.</summary>
    public ChallengerPresentationSample Sample(int tick, int outgoingFadeTicks)
    {
        if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
        if (outgoingFadeTicks < 0) throw new ArgumentOutOfRangeException(nameof(outgoingFadeTicks));
        // The caller passes the effective fade duration, which can include the AIR animation,
        // or zero if the motif's fade policy cut immediately.
        return new(tick >= PauseTick, tick == SoundTick, tick == DisplayTicks,
            DisplayTicks >= 0 && (long)tick >= (long)DisplayTicks + outgoingFadeTicks);
    }
}

public readonly record struct ChallengerPresentationSample(bool FreezeBattle, bool PlaySound,
    bool StartFadeOut, bool ReadyToTransfer);
