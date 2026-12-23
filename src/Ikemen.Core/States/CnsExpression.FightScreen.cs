// Ikemen GO v1.0.0 compiler.go FightScreenState/FightScreenVar and bytecode.go.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private Operand ReadFightScreenState()
    {
        string field = ReadFightScreenField("FightScreenState");
        Func<RoundAnnouncementFrame, bool> read = field switch
        {
            "rounddisplay" => frame => frame.RoundVisible,
            "fightdisplay" => frame => frame.FightVisible,
            "kodisplay" => frame => frame.FinishVisible,
            "windisplay" => frame => frame.ResultVisible,
            _ => throw Error($"Invalid FightScreenState field '{field}'")
        };
        return Runtime(fighter => CnsValue.Bool(read(fighter.ScriptRoundAnnouncement)));
    }

    private Operand ReadFightScreenVar()
    {
        string field = ReadFightScreenField("FightScreenVar");
        if (field == "info.name") return ReadNameComparison("fight screen", fighter => fighter.ScriptFightScreenInfo.Name ?? "");
        if (field == "info.author") return ReadNameComparison("fight screen author", fighter => fighter.ScriptFightScreenInfo.Author ?? "");
        return Runtime(field switch
        {
            "info.localcoord.x" => f => new(f.ScriptFightScreenInfo.Width),
            "info.localcoord.y" => f => new(f.ScriptFightScreenInfo.Height),
            "round.ctrl.time" => f => new(f.ScriptRoundTiming?.ControlTime ?? 0),
            "round.over.hittime" => f => new(f.ScriptRoundTiming?.OverHitTime ?? 0),
            "round.over.time" => f => new(f.ScriptRoundTiming?.AuthoredOverTime ?? 0),
            "round.over.waittime" => f => new(f.ScriptRoundTiming?.OverWaitTime ?? 0),
            "round.over.wintime" => f => new(f.ScriptRoundTiming?.OverWinTime ?? 0),
            "round.slow.time" => f => new(f.ScriptRoundTiming?.KnockoutSlowTime ?? 0),
            "round.start.waittime" => f => new(f.ScriptRoundTiming?.StartWait ?? 0),
            "round.callfight.time" => f => new(f.ScriptRoundTiming?.FightCallTime ?? 0),
            "time.framespercount" => f => new(f.ScriptRoundTiming?.FramesPerCount ?? 0),
            _ => throw Error($"Invalid FightScreenVar field '{field}'")
        });
    }

    private string ReadFightScreenField(string trigger)
    {
        if (!Take("(")) throw Error($"Expected {trigger} field");
        string field = Identifier();
        if (!Take(")")) throw Error($"Expected closing {trigger} parenthesis");
        return field;
    }
}

public sealed partial class FighterStateMachine
{
    internal Func<RoundAnnouncementFrame>? ReadRoundAnnouncement { private get; set; }
    internal RoundAnnouncementFrame ScriptRoundAnnouncement => ReadRoundAnnouncement?.Invoke() ?? RoundAnnouncementFrame.Inactive;
    internal RoundTiming? ScriptRoundTiming { get; set; }
    internal FightScreenScriptInfo ScriptFightScreenInfo { get; set; } = FightScreenScriptInfo.Default;
    internal Func<int>? ReadSignedRoundClock { private get; set; }
    internal Func<bool>? ReadGameBarsHidden { private get; set; }
    internal int SignedRoundClock => ReadSignedRoundClock?.Invoke() ?? 0;
    internal bool GameBarsHidden => ReadGameBarsHidden?.Invoke() ?? false;
    internal Func<int>? ReadIntroState { private get; set; }
    internal Func<int>? ReadOutroState { private get; set; }
    internal int ScriptIntroState => ReadIntroState?.Invoke() ?? 0;
    internal int ScriptOutroState => ReadOutroState?.Invoke() ?? 0;
}
