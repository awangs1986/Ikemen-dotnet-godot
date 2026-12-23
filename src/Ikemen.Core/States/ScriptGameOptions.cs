// Ikemen GO v1.0.0 compiler.go GameOption, bytecode.go OC_const_gameoption,
// iniutils.go GetValue. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Text;

namespace Ikemen.Core.States;

/// <summary>Match-scoped view of sys.cfg. Reading a trigger never opens a file, parses an
/// arbitrary INI property or exposes a string. The field's Go type decides its CNS type.</summary>
internal sealed class ScriptGameOptions
{
    private readonly Lazy<FrozenDictionary<string, CnsValue>> values;

    private ScriptGameOptions(Func<DesktopConfiguration> source) => values = new(() => Capture(source()));

    internal static ScriptGameOptions Embedded { get; } = FromSources(null, null);

    internal static ScriptGameOptions FromSources(byte[]? defaults, byte[]? user) =>
        new(() => DesktopConfiguration.FromSources(
            defaults is null ? null : Encoding.UTF8.GetString(defaults),
            user is null ? null : Encoding.UTF8.GetString(user)));

    internal static ScriptGameOptions FromSession(DesktopConfiguration configuration)
    {
        // Delayed compilation, retained fighters and rollback must see the same session,
        // even if the launcher subsequently edits its own configuration.
        var snapshot = configuration.Snapshot();
        return new(() => snapshot);
    }

    internal CnsValue Read(string path) => values.Value.GetValueOrDefault(path, CnsValue.Bool(false));

    private static FrozenDictionary<string, CnsValue> Capture(DesktopConfiguration configuration)
    {
        var result = new Dictionary<string, CnsValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, kind) in DesktopConfigurationFields.ScriptFields(configuration))
        {
            int dot = path.IndexOf('.');
            string section = path[..dot], key = path[(dot + 1)..];
            result.Add(path, kind switch
            {
                ConfigurationFieldKind.Flag => CnsValue.Bool(configuration.GetFlag(section, key)),
                ConfigurationFieldKind.Float32 => CnsValue.Float(configuration.GetFloat(section, key, 0)),
                ConfigurationFieldKind.Int32 or ConfigurationFieldKind.NativeInt => new(configuration.GetInt(section, key)),
                _ => throw new InvalidOperationException($"Non-scalar game option: {path}"),
            });
        }
        return result.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
