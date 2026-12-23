// Ikemen GO v1.0.0 compiler.go CharCompiler.Compile and input.go CommandList.
// See ../THIRD-PARTY-NOTICES.txt for the upstream copyright and MIT license.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

namespace Ikemen.Core.Commands;

public sealed record CommandDiagnostic(string Source, int Line, string Name, string Message);

public sealed class FighterCommandSet
{
    private readonly CommandDefinition[] definitions;
    private readonly Dictionary<string, int> ordinals;
    private FighterCommandSet(CommandDefinition[] definitions, CommandDiagnostic[] diagnostics)
    {
        this.definitions = definitions;
        Diagnostics = Array.AsReadOnly(diagnostics);
        // input.go:2923-2948 groups duplicate spellings at the first ordinal.
        ordinals = new(StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var command in definitions)
            if (ordinals.TryAdd(command.Name, names.Count)) names.Add(command.Name);
        Names = names.AsReadOnly();
    }

    public IReadOnlyList<CommandDiagnostic> Diagnostics { get; }
    public IReadOnlyList<string> Names { get; }
    internal int Ordinal(string name) => ordinals.GetValueOrDefault(name, -1);
    public FighterCommandBuffer CreatePlayer() => CreatePlayer(OpposingDirectionResolution.Neutral);

    public FighterCommandBuffer CreatePlayer(OpposingDirectionResolution resolution) => new(this, definitions, resolution);

    // script.go commandAdd uses the UI CommandList defaults, not a fighter's
    // [Remap], compatibility version, or configured combat timing overrides.
    internal static FighterCommandSet ForRoster(IEnumerable<string> symbols)
    {
        var remap = new Dictionary<Key, Key>();
        var commands = symbols.Distinct(StringComparer.Ordinal).Select(name =>
        {
            var steps = CommandDefinition.Parse(name, remap, true, out var error);
            if (error is not null) throw new FormatException($"select.def: slot command '{name}': {error}");
            return new CommandDefinition(name, steps, CommandDefinition.EvaluationOrder(steps),
                15, 15, 1, true, true, true);
        });
        return new(commands.ToArray(), []);
    }

    public static FighterCommandSet Load(string gameRoot, CharacterPackage package) => Load(gameRoot, package, null);

    internal static FighterCommandSet Load(string gameRoot, CharacterPackage package, CommandTimingParameters? timing)
    {
        var sections = new List<CharacterSection>();
        foreach (var file in package.Dependencies.Where(d => d.Kind is CharacterResourceKind.Commands or CharacterResourceKind.CommonCommands))
            sections.AddRange(CharacterIni.Read(file.Path, CharacterFileSearch.ReadVerified(gameRoot, file.Path, file.Sha256)));
        var info = CharacterIni.Read(package.Definition,
            CharacterFileSearch.ReadVerified(gameRoot, package.Definition, package.DefinitionSha256))
            .FirstOrDefault(section => section.Name == "info");
        bool legacy = IsLegacy(info?.Get("ikemenversion")?.Text ?? "");
        var defaults = sections.FirstOrDefault(s => s.Name == "defaults");
        var remap = new Dictionary<Key, Key>();
        if (sections.FirstOrDefault(s => s.Name == "remap") is { } mapping)
            foreach (var entry in mapping.Values.Values)
                if (Button(entry.Key) is Key from && Button(entry.Text.ToLowerInvariant()) is Key to) remap[from] = to;

        var commands = new List<CommandDefinition>();
        var diagnostics = new List<CommandDiagnostic>();
        foreach (var section in sections.Where(s => s.Name.StartsWith("command", StringComparison.Ordinal)))
        {
            var nameValue = section.Get("name");
            if (nameValue is not null && !(nameValue.Text.Length >= 2 && nameValue.Text[0] == '"' && nameValue.Text[^1] == '"'))
                throw new FormatException($"{nameValue.Source}:{nameValue.Line}: command name must be quoted.");
            string name = CharacterIni.Unquote(nameValue?.Text ?? "", false);
            var declaration = section.Get("command");
            int Option(string key, int fallback)
            {
                int def = Integer(defaults?.Get("command." + key), fallback);
                return Integer(section.Get(key), def);
            }
            bool Flag(string key, bool fallback)
                => Option(key, fallback ? 1 : 0) != 0;
            var time = timing?.Time ?? Option("time", 15);
            var stepTime = timing?.StepTime ?? Option("steptime", -1);
            var bufferTime = Math.Max(1, Option("buffer.time", 1));
            var steps = CommandDefinition.Parse(declaration?.Text ?? "", remap, Flag("autogreater", true), out var error);
            if (error is not null && declaration is not null)
            {
                if (!legacy) throw new FormatException($"{declaration.Source}:{declaration.Line}: command \"{name}\": {error}");
                diagnostics.Add(new(declaration.Source, declaration.Line, name, error));
            }

            // CharCompiler applies backward compatibility after computing loop order.
            var order = CommandDefinition.EvaluationOrder(steps);
            if (legacy)
            {
                foreach (var step in steps)
                    if (!step.Any && step.Keys.Any(k => k.Held))
                        for (int i = 0; i < step.Keys.Length; i++) step.Keys[i] = step.Keys[i] with { Held = true };
                if (steps.Length > 0 && steps.All(s => s.Keys.All(k => k.Held))) bufferTime = 1;
            }
            commands.Add(new(name, steps, order, time, stepTime <= 0 ? time : stepTime, timing?.BufferTime ?? bufferTime,
                Flag("buffer.shared", true), Flag("buffer.hitpause", true), Flag("buffer.pauseend", true)));
        }
        return new(commands.ToArray(), diagnostics.ToArray());
    }

    private static int Integer(IniValue? value, int fallback)
    {
        var first = value?.Text.Split(',')[0].Trim();
        return string.IsNullOrEmpty(first) ? fallback : CharacterIni.ReadInteger(first);
    }

    private static Key? Button(string name) =>
        name.Length == 1 && Enum.TryParse<Key>(name, out var key) && key > Key.N && key.ToString() == name ? key : null;

    private static bool IsLegacy(string version)
    {
        foreach (var part in version.Split('.').Take(2))
        {
            if (!ushort.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var field)) break;
            if (field != 0) return false;
        }
        return true;
    }
}
