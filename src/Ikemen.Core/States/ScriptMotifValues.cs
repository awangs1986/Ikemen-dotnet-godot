// Ikemen GO v1.0.0 motif.go (overrideParams), iniutils.go (GetValue) and
// bytecode.go (OC_const_motifvar). See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ikemen.Core.States;

/// <summary>Typed, match-local view of a motif. No reflection, file reads or parsing of arbitrary
/// user keys during script evaluation. Rollback and retained players share the same snapshot.</summary>
internal sealed partial class ScriptMotifValues
{
    private enum Kind { Integer, Boolean, Float }
    private readonly record struct Field(Kind Kind, CnsValue Default, int? Blank = null);
    private static readonly Lazy<FrozenDictionary<string, Field>> Schema = new(DefineFields);
    private readonly Lazy<FrozenDictionary<string, CnsValue>>? authored;

    // main.lua starts early Quick VS before loading even defaultMotif.ini. The
    // Go Motif struct still exists: a known float reads as 0.0, not bool false.
    internal static ScriptMotifValues Unloaded { get; } = new();
    private ScriptMotifValues() { }

    // MatchDefinition owns this freshly parsed, first-assignment-wins motif. Do not retain
    // the launcher's mutable configuration, or re-open the file when a fighter first queries it.
    internal ScriptMotifValues(DesktopConfiguration motif, string language) =>
        authored = new(() => Capture(motif, language));

    internal CnsValue Read(string path)
    {
        if (!Schema.Value.TryGetValue(path, out var field)) return CnsValue.Bool(false);
        if (authored is null)
            return field.Kind switch
            {
                Kind.Float => CnsValue.Float(0),
                Kind.Boolean => CnsValue.Bool(false),
                _ => new CnsValue(0),
            };
        return authored.Value.GetValueOrDefault(path, field.Default);
    }

    private static FrozenDictionary<string, CnsValue> Capture(DesktopConfiguration motif, string language)
    {
        var schema = Schema.Value;
        var values = new Dictionary<string, CnsValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var prefix in schema.Keys.Select(k => k[..k.IndexOf('.')]).Distinct(StringComparer.Ordinal))
        {
            string section = prefix.Replace('_', ' ');
            Apply(section);
            if (language.Length != 0) Apply(language + "." + section);

            void Apply(string name)
            {
                foreach (var (key, raw) in motif.SectionEntries(name))
                {
                    string path = prefix + "." + key;
                    if (!schema.TryGetValue(path, out var field)) continue;
                    var prior = values.GetValueOrDefault(path, field.Default);
                    values[path] = Parse(raw.Trim(), field, prior);
                }
            }
        }

        // User destination > user source > default destination > default source.
        // Resolve each side's variants before copying the side into p3..p8.
        Inherit("title_info.loading.", "title_info.loading.wait.");
        Inherit("option_info.menu.", "option_info.keymenu.");
        Inherit("title_info.loading.", "vs_screen.loading.wait.");
        foreach (string variant in new[] { "active", "active2", "done" })
            Inherit("select_info.stage.", $"select_info.stage.{variant}.");
        foreach (string portrait in new[] { "select_info.portrait.", "select_info.stage.portrait.", "vs_screen.stage.portrait." })
            Inherit(portrait, portrait + "loading.");
        foreach (string item in new[] { "rank", "result", "name" })
        foreach (string variant in new[] { "active", "active2" })
            Inherit($"hiscore_info.item.{item}.", $"hiscore_info.item.{item}.{variant}.");
        for (int side = 1; side <= 2; side++)
        {
            string select = $"select_info.p{side}.";
            foreach (string face in new[] { "face.", "face2." })
            foreach (string variant in new[] { "done.", "random.", "slot.", "loading." })
                Inherit(select + face, select + face + variant, skipAnim: variant is "random." or "slot.");
            Inherit(select + "face.", select + "palmenu.preview.", skipAnim: true);
            Inherit(select + "teammenu.item.", select + "teammenu.item.active.");
            Inherit(select + "teammenu.item.", select + "teammenu.item.active2.");
            Inherit($"dialogue_info.p{side}.face.", $"dialogue_info.p{side}.face.active.");
            foreach (string source in new[] { $"vs_screen.p{side}.", $"vs_screen.p{side}.face2." })
            {
                Inherit(source, source + "done.");
                Inherit(source, source + "loading.");
            }
            foreach (string screen in new[] { "select_info", "vs_screen", "continue_screen", "win_screen", "victory_screen" })
            for (int seat = side + 2; seat <= 8; seat += 2)
                Inherit($"{screen}.p{side}.", $"{screen}.p{seat}.");
        }
        return values.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

        void Inherit(string from, string to, bool skipAnim = false)
        {
            foreach (var (path, value) in values.Where(pair =>
                pair.Key.StartsWith(from, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                string suffix = path[from.Length..];
                if (skipAnim && suffix.Equals("anim", StringComparison.OrdinalIgnoreCase)) continue;
                string destination = to + suffix;
                if (schema.TryGetValue(destination, out var target) && target.Kind == schema[path].Kind)
                    values.TryAdd(destination, value);
            }
        }
    }

    private static CnsValue Parse(string raw, Field field, CnsValue prior)
    {
        if (raw.Length == 0) return field.Blank is { } reset ? new(reset) : prior;
        switch (field.Kind)
        {
            case Kind.Boolean:
                return raw switch
                {
                    "1" or "t" or "T" or "true" or "True" or "TRUE" => CnsValue.Bool(true),
                    "0" or "f" or "F" or "false" or "False" or "FALSE" => CnsValue.Bool(false),
                    _ => prior,
                };
            case Kind.Integer:
                return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)
                    ? new(unchecked((int)n)) : prior;
            case Kind.Float:
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double input))
                    return prior;
                // The struct stores float32 before GetValue rounds to six decimal places.
                return CnsValue.Float((float)Math.Round((float)input, 6, MidpointRounding.AwayFromZero));
            default:
                throw new InvalidOperationException("Unknown MotifVar scalar kind.");
        }
    }
}
