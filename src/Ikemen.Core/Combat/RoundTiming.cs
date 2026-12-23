using System;
using System.Linq;
using Ikemen.Core.Animation;
using Ikemen.Core.Content;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

/// <summary>The effective fight-screen timing used by a match.</summary>
public sealed record RoundTiming(int StartWait, int ControlTime, int RoundCallTime, int FightCallTime,
    int TimeLimit)
{
    public int OverHitTime { get; init; } = 10;
    public int OverWaitTime { get; init; } = 45;
    public int OverWinTime { get; init; } = 45;
    public int ForceWinTime { get; init; } = 900;
    public int OverTime { get; init; } = 210;
    internal int AuthoredOverTime { get; init; } = 210;
    public int FadeOutDuration { get; init; } = 30;
    internal ScreenpackFadeStyle FadeIn { get; init; } = new(30, 0, 0, 0, -1, new(-1, 0));
    internal ScreenpackFadeStyle FadeOut { get; init; } = new(30, 0, 0, 0, -1, new(-1, 0));
    public int FramesPerCount { get; init; } = 60;
    internal int KnockoutSlowTime { get; init; } = 60;
    internal int KnockoutSlowFadeTime { get; init; } = 45;
    internal float KnockoutSlowSpeed { get; init; } = .25f;
    internal RoundCallLengths RoundCall { get; init; } = RoundCallLengths.Default;
    internal RoundAnnouncementTimings AnnouncementTimings { get; init; } = RoundAnnouncementTimings.Default;
    public int ShutterTime { get; init; } = 15;
    public PaletteEffectRgb ShutterColor { get; init; }

    internal static RoundTiming Read(CharacterSection? round, CharacterSection? info, AirActionTable actions,
        int framesPerCount, int timeLimit, RoundTimingParameters? parameters)
    {
        var fadeOut = ReadFade("fadeout");
        int overTime = parameters?.OverTime ?? Math.Max(1, Int("over.time", 210));
        int slowTime = parameters?.KnockoutSlowTime ?? Int("slow.time", 60);
        var timing = new RoundTiming(parameters?.StartWait ?? Math.Max(1, Int("start.waittime", 30)),
            parameters?.ControlTime ?? Math.Max(1, Int("ctrl.time", 30)),
            parameters?.RoundCallTime ?? Int("round.time", 0),
            parameters?.FightCallTime ?? Int("callfight.time", 60), Math.Max(-1, timeLimit))
        {
            OverHitTime = parameters?.OverHitTime ?? Math.Max(1, Int("over.hittime", 10)),
            OverWaitTime = parameters?.OverWaitTime ?? Math.Max(1, Int("over.waittime", 45)),
            OverWinTime = parameters?.OverWinTime ?? Math.Max(1, Int("over.wintime", 45)),
            ForceWinTime = parameters?.ForceWinTime ?? Math.Max(1, Int("over.forcewintime", 900)),
            OverTime = Math.Max(overTime, fadeOut.Time),
            AuthoredOverTime = overTime,
            FadeOutDuration = fadeOut.Time,
            FadeOut = fadeOut,
            FadeIn = ReadFade("fadein"),
            FramesPerCount = framesPerCount,
            KnockoutSlowTime = slowTime,
            KnockoutSlowFadeTime = Math.Min(slowTime, parameters?.KnockoutSlowFadeTime
                ?? Int("slow.fadetime", (int)(slowTime * .75f))),
            KnockoutSlowSpeed = parameters?.KnockoutSlowSpeed ?? Math.Clamp(Float("slow.speed", .25f), .01f, 1f),
            RoundCall = RoundCallLengths.Read(round, actions),
            AnnouncementTimings = RoundAnnouncementTimings.Read(round, info, actions),
            ShutterTime = parameters?.ShutterTime ?? Math.Clamp(Int("shutter.time", 15), 0, int.MaxValue / 2),
            ShutterColor = ReadColor(round?.Get("shutter.col"))
        };

        // The simulation uses a signed counter for both the opening and the end of the round.
        if (parameters is not null && ((long)timing.StartWait + timing.ControlTime + 1 > int.MaxValue
            || (long)timing.OverWaitTime + timing.OverTime + 2 > int.MaxValue))
            throw new ArgumentException("Combined round durations exceed the fight clock's range.", nameof(parameters));
        return timing;

        ScreenpackFadeStyle ReadFade(string prefix)
        {
            int animation = Int(prefix + ".anim", -1);
            var action = animation >= 0 ? actions.Find(animation) : null;
            // Anim.GetLength counts an infinite element once. A missing action uses the color fade.
            int length = action?.Elements.Sum(element => element.Duration == -1 ? 1 : Math.Max(0, element.Duration)) ?? 0;
            var color = ReadColor(round?.Get(prefix + ".col"));
            var sound = round?.Get(prefix + ".snd")?.Text.Split(',', StringSplitOptions.TrimEntries) ?? [];
            return new(length > 0 ? length : Math.Max(0, Int(prefix + ".time", 30)),
                (byte)color.Red, (byte)color.Green, (byte)color.Blue, length > 0 ? animation : -1,
                new(sound is [var group, ..] && group.Length > 0 ? CharacterIni.ReadInteger(group) : -1,
                    sound is [_, var number, ..] ? CharacterIni.ReadInteger(number) : 0));
        }
        int Int(string key, int fallback) => round?.Get(key) is { Text.Length: > 0 } value
            ? CharacterIni.ReadInteger(value.Text) : fallback;
        float Float(string key, float fallback) => round?.Get(key) is { Text.Length: > 0 } value
            ? FighterStateProgram.ReadFloat(value.Text) : fallback;
    }

    private static PaletteEffectRgb ReadColor(IniValue? setting)
    {
        var fields = setting?.Text.Split(',', StringSplitOptions.TrimEntries) ?? [];
        int Channel(int index) => index < fields.Length ? CharacterIni.ReadInteger(fields[index]) & 0xff : 0;
        return new(Channel(0), Channel(1), Channel(2));
    }
}
