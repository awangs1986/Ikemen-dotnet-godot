// Ikemen GO v1.0.0 char.go: Char.appendToClipboard and bytecode.go clipboard controllers.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private List<string> debugClipboard = new();

    internal IReadOnlyList<string>? SampleDebugClipboard() => debugClipboard.Count == 0
        ? null : Array.AsReadOnly(debugClipboard.ToArray());

    internal void SetDebugLife(int amount, int redLife, bool protectRound)
    {
        if (Alive && !protectRound) Life = Math.Clamp(amount, 0, LifeMax);
        SetRedLife(redLife, protectRound);
    }

    internal void FillDebugMeters(bool powerAllowed, bool protectRound)
    {
        // Debug setPower writes the selected character's meter directly.
        if (powerAllowed) FillOwnPower();
        SetStunPoints(dizzy: false, GuardPointsMax, protectRound);
        SetStunPoints(dizzy: true, DizzyPointsMax, protectRound);
    }

    internal void ClearDebugDizzy() => Dizzy = false;

    internal void RequestDebugStanding() => RequestState(0, this);

    private FighterStateProgram? consoleStringProgram;

    private void PrintToConsole(StateController controller)
    {
        VisitConsoleArgumentGroups(controller);
        var message = controller.ConsoleMessage!;
        var values = ScriptConsoleMessage.Evaluate(message.Arguments, this);
        // A continued SelfState can leave the old instructions running with the
        // string pool of the state most recently entered on this action pass.
        var pool = consoleStringProgram ?? ExecutingStateOwner.program;
        if (pool.ReadScriptString(message.StringIndex) is not { } template) return;
        foreach (string line in ScriptConsoleMessage.Format(template, values).Split('\n'))
        {
            Console.WriteLine(line);
            AppendConsoleLine?.Invoke(line);
        }
    }

    private void VisitConsoleArgumentGroups(StateController controller)
    {
        // displayToClipboardSub emits redirect, params, text. ClearClipboard only has a zero-width action.
        if (controller.Parameters.ContainsKey("redirectid")) VisitScriptArgumentGroup(1);
        if (controller.ConsoleMessage is not { } text) VisitScriptArgumentGroup(0);
        else
        {
            if (text.Arguments.Length > 0) VisitScriptArgumentGroup(text.Arguments.Length);
            VisitScriptArgumentGroup(1);
        }
    }

    private void ApplyDebugClipboard(StateController controller)
    {
        string verb = controller.Kind switch
        {
            "displaytoclipboard" => "DisplayToClipboard",
            "appendtoclipboard" => "AppendToClipBoard",
            _ => "ClearClipboard",
        };
        if (controller.Parameters.ContainsKey("redirectid")) VisitScriptArgumentGroup(1);
        else VisitConsoleArgumentGroups(controller);
        if (ResolveControllerTarget(controller.Parameters, verb, scriptConsole: true) is not { } target) return;
        VisitConsoleArgumentGroups(controller);
        // Resolve the recipient before evaluating any arguments, but retain the caller for expressions.
        string? message = controller.ConsoleMessage?.Format(this);
        var rows = target.debugClipboard;
        if (controller.Kind != "appendtoclipboard") rows.Clear();
        if (message is null) return;
        string[] lines = message.Split('\n');
        int start = 0;
        if (rows.Count > 0)
        {
            rows[^1] += lines[0];
            start = 1;
        }
        for (int i = start; i < lines.Length; i++) rows.Add(lines[i]);
        int overflow = rows.Count - target.ScriptOptions.ClipboardRows;
        if (overflow > 0) rows.RemoveRange(0, overflow);
    }
}
