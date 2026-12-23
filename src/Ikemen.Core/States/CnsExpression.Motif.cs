// Ikemen GO v1.0.0 compiler.go MotifState and bytecode.go.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private Operand ReadMotifVar()
    {
        string field = ReadFightScreenField("MotifVar");
        internString?.Invoke(field);
        return Runtime(fighter => fighter.MotifVariables?.Read(field) ?? CnsValue.Bool(false));
    }

    private Operand ReadMotifState()
    {
        string field = ReadFightScreenField("MotifState");
        if (field == "victoryscreen") return Runtime(fighter => CnsValue.Bool(fighter.ScriptVictoryActive));
        if (field == "winscreen") return Runtime(fighter => CnsValue.Bool(fighter.ScriptResultsActive));
        if (field == "demo") return Runtime(fighter => CnsValue.Bool(fighter.ScriptDemoActive));
        if (field == "challenger") return Runtime(fighter => CnsValue.Bool(fighter.MotifActivity?.Challenger == true));
        if (field == "menu") return Runtime(fighter => CnsValue.Bool(fighter.MotifActivity?.Menu == true));
        if (field == "hiscore") return Runtime(fighter => CnsValue.Bool(fighter.MotifActivity?.Hiscore == true));
        if (field == "dialogue") return Runtime(fighter => CnsValue.Bool(fighter.ScriptDialogueActive));
        Func<ScriptContinuePhase, bool> read = field switch
        {
            "continuescreen" => phase => phase != ScriptContinuePhase.Inactive,
            "continueyes" => phase => phase == ScriptContinuePhase.ConfirmedYes,
            "continueno" => phase => phase == ScriptContinuePhase.ConfirmedNo,
            _ => throw Error($"Invalid MotifState field '{field}'")
        };
        return Runtime(fighter => CnsValue.Bool(read(fighter.ReadScriptContinuePhase())));
    }
}

public sealed partial class FighterStateMachine
{
    internal ScriptMotifValues? MotifVariables { get; set; }
    internal MatchMotifActivity? MotifActivity { get; set; }
    internal Func<ScriptContinuePhase>? GetScriptContinuePhase { private get; set; }
    internal Func<bool>? GetScriptVictoryActive { private get; set; }
    internal bool ScriptVictoryActive => GetScriptVictoryActive?.Invoke() ?? false;
    internal Func<bool>? GetScriptResultsActive { private get; set; }
    internal bool ScriptResultsActive => GetScriptResultsActive?.Invoke() ?? false;
    // Read the owning match phase directly; IntroState is a separate signal.
    internal bool ScriptDialogueActive => Dialogue?.Active ?? false;
    internal Func<bool>? GetScriptDemoActive { private get; set; }
    internal bool ScriptDemoActive => GetScriptDemoActive?.Invoke() ?? false;
    internal ScriptContinuePhase ReadScriptContinuePhase() => GetScriptContinuePhase?.Invoke() ?? ScriptContinuePhase.Inactive;
}
