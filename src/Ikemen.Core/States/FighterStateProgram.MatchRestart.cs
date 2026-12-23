// Ikemen GO v1.0.0 compiler_functions.go matchRestart and bytecode.go matchRestart.Run.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Linq;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal sealed record MatchRestartScript(CnsExpression[] Reload, string? StageDefinition, string?[] CharacterDefinitions,
    CnsExpression[] PreserveVariables, CnsExpression?[] Palettes,
    CnsExpression? ResetMatch, string Location)
{
    internal const int MaxSlots = 12;

    internal MatchRestartRequest Evaluate(FighterStateMachine caller)
    {
        int reload = SlotFlags(Reload, caller);
        int preserve = SlotFlags(PreserveVariables, caller);
        // Palette expressions can write variables even when the loader never uses the result.
        int?[] palettes = Palettes.Select(palette => palette?.Invoke(caller).Integer).ToArray();
        bool reset = ResetMatch?.Invoke(caller).Boolean ?? false;
        return new(reload, (1 << Reload.Length) - 1, StageDefinition, CharacterDefinitions, preserve, palettes,
            reset, caller.MatchRestartDefinition, Location);
    }

    private static int SlotFlags(CnsExpression[] expressions, FighterStateMachine caller)
    {
        int flags = 0;
        for (int index = 0; index < expressions.Length; index++)
            if (expressions[index](caller).Boolean) flags |= 1 << index;
        return flags;
    }
}

public sealed partial class FighterStateProgram
{
    internal bool UsesMatchRestart { get; private set; }

    private static readonly string[] MatchRestartDefinitions = Enumerable.Range(1, 8).Select(slot => $"p{slot}def").ToArray();
    private static readonly string[] MatchRestartPalettes = Enumerable.Range(1, 8).Select(slot => $"p{slot}palette").ToArray();
    private static readonly string[] MatchRestartParameters =
        ["reload", "stagedef", .. MatchRestartDefinitions, "preservevars", .. MatchRestartPalettes, "resetmatch"];

    private MatchRestartScript CompileMatchRestart(string source, int number, Section section)
    {
        var reload = ReadList("reload");
        return new(reload, ReadPath("stagedef"), MatchRestartDefinitions.Select(ReadPath).ToArray(),
            ReadList("preservevars"), MatchRestartPalettes.Select(ReadValue).ToArray(),
            ReadValue("resetmatch"), $"{source}:{section.Line}");

        CnsExpression? ReadValue(string key) => section.Get(key) is { } field
            ? CompileValue(field, number, "matchrestart", locals: section.Locals) : null;

        string? ReadPath(string key)
        {
            if (section.Get(key) is not { } field) return null;
            if (field.Text.Length >= 2 && field.Text[0] == '"' && field.Text[^1] == '"')
                return field.Text[1..^1];
            throw Invalid(field, "Expected a quoted DEF path.");
        }

        CnsExpression[] ReadList(string key)
        {
            if (section.Get(key) is not { } field) return [];
            try
            {
                var expressions = NewExpressionCompiler(field.Text, section.Locals).CompileArguments();
                if (expressions.Length is < 1 or > MatchRestartScript.MaxSlots)
                    throw new FormatException($"Expected 1 to {MatchRestartScript.MaxSlots} slot expressions.");
                return expressions;
            }
            catch (FormatException error)
            {
                throw Invalid(field, error.Message);
            }
        }

        StateCompileException Invalid(IniValue field, string message) =>
            new(new(source, field.Line, number, "matchrestart", field.Key, field.Text, message));
    }
}
