// Ikemen GO v1.0.0 compiler.go bgmvar and bytecode.go OC_ex2_bgmvar_*. See THIRD-PARTY-NOTICES.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private Operand ReadBackgroundMusicVariable()
    {
        if (!Take("(")) throw Error("Expected BgmVar field");
        string field = Identifier();
        if (!Take(")")) throw Error("Expected closing BgmVar parenthesis");
        if (field == "filename")
            return ReadNameComparison("background music file", f => f.ScriptMusicState.FileName ?? "");

        Func<CombatMusicScriptState, int> read = field switch
        {
            "length" => s => unchecked((int)(s.Transport?.Length ?? 0)),
            "loop" => s => s.Loop,
            "loopcount" => s => s.Transport?.RemainingWraps ?? 0,
            "loopend" => s => unchecked((int)(s.Transport?.LoopEnd ?? 0)),
            "loopstart" => s => unchecked((int)(s.Transport?.LoopStart ?? 0)),
            "position" => s => unchecked((int)(s.Transport?.Position ?? 0)),
            "startposition" => s => s.StartPosition,
            "volume" => s => s.Volume,
            _ => throw Error($"Invalid BgmVar field '{field}'"),
        };
        return Runtime(f => new(read(f.ScriptMusicState)));
    }
}

public sealed partial class FighterStateMachine
{
    internal Func<CombatMusicScriptState>? ReadMusicScriptState { private get; set; }

    internal CombatMusicScriptState ScriptMusicState => ReadMusicScriptState?.Invoke() ?? default;
}
