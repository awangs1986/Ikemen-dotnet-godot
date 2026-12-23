using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Kind = Ikemen.Core.ConfigurationFieldKind;

namespace Ikemen.Core.Replay;

internal static class ReplayHostSettings
{
    private const NumberStyles SignedInteger = NumberStyles.AllowLeadingSign;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // Host sync tags in Ikemen GO v1.0.0 src/config.go and src/rollback.go.
    private static readonly IReadOnlyDictionary<string, Kind> Fields = DesktopConfigurationFields.Synchronized;
    private static readonly Regex CommonList = new(@"\ACommon\.(?:Air|Cmd|Const|Fx|Lua|Modules|States)[0-9]*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static IEnumerable<ReplaySetting> Capture(DesktopConfiguration configuration)
    {
        var settings = new List<ReplaySetting>();
        foreach (var (path, kind) in Fields)
        {
            string value = ReadEffectiveValue(configuration, path, kind);
            settings.Add(new ReplaySetting(path, kind == Kind.Float32 ? FormatSyncFloat(value) : value));
        }

        var commonPaths = configuration.SectionEntries("Common")
            .Select(entry => "Common." + entry.Key.ToLowerInvariant())
            .Where(path => CommonList.IsMatch(path))
            .Distinct(StringComparer.Ordinal);
        foreach (string path in commonPaths)
            settings.Add(new ReplaySetting(path, ReadEffectiveValue(configuration, path, Kind.StringList)));

        return settings.OrderBy(setting => setting.Path, StringComparer.Ordinal);
    }

    internal static ReplayHostSettingIssueKind? Apply(DesktopConfiguration configuration, ReplaySetting setting)
    {
        if (!Fields.TryGetValue(setting.Path, out var kind))
        {
            if (!CommonList.IsMatch(setting.Path))
                return ReplayHostSettingIssueKind.UnknownPath;
            kind = Kind.StringList;
        }

        var (section, key) = SplitPath(setting.Path);
        string previous = kind == Kind.Int32Pair ? ReadEffectiveValue(configuration, setting.Path, kind) : "";
        bool valid = TryRead(kind, setting.Value.Trim(), previous, out var effective);
        if (effective is not null)
            configuration.SetOption(section, key, effective);
        return valid ? null : ReplayHostSettingIssueKind.InvalidValue;
    }

    private static (string Section, string Key) SplitPath(string path)
    {
        int dot = path.IndexOf('.');
        return (path[..dot], path[(dot + 1)..]);
    }

    private static string ReadEffectiveValue(DesktopConfiguration configuration, string path, Kind kind)
    {
        var (section, key) = SplitPath(path);
        string value = kind switch { Kind.StringList => "", Kind.Int32Pair => "0, 0", _ => "0" };
        foreach (string assignment in configuration.ValuesForAssignment(section, key))
        {
            // An invalid scalar leaves its previous value. An array can apply a valid prefix before failing.
            TryRead(kind, assignment.Trim(), value, out var effective);
            if (effective is not null)
                value = effective;
        }
        return value;
    }

    private static bool TryRead(Kind kind, string value, string previous, out string? effective)
    {
        effective = null;
        if (value.Length == 0)
        {
            // The original clears arrays and lists, and keeps the existing scalar.
            effective = kind switch { Kind.StringList => "", Kind.Int32Pair => "0, 0", _ => null };
            return true;
        }

        switch (kind)
        {
            case Kind.Flag:
                effective = value switch
                {
                    "1" or "t" or "T" or "true" or "TRUE" or "True" => "1",
                    "0" or "f" or "F" or "false" or "FALSE" or "False" => "0",
                    _ => null,
                };
                return effective is not null;
            case Kind.Int32:
            case Kind.NativeInt:
                if (!long.TryParse(value, SignedInteger, Invariant, out var number))
                    return false;
                effective = (kind == Kind.Int32 ? unchecked((int)number) : number).ToString(Invariant);
                return true;
            case Kind.Float32:
                if (!TryReadFloat(value, out var fraction))
                    return false;
                effective = fraction.ToString("R", Invariant);
                return true;
            case Kind.Int32Pair:
                return ReadPair(value, previous, out effective);
            case Kind.StringList:
                effective = string.Join(", ", value.Split(',', StringSplitOptions.TrimEntries).Select(item => item.Trim('"')));
                return true;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static bool TryReadFloat(string text, out float value)
    {
        switch (text.ToLowerInvariant())
        {
            case "nan":
                value = float.NaN;
                return true;
            case "inf":
            case "+inf":
            case "infinity":
            case "+infinity":
                value = float.PositiveInfinity;
                return true;
            case "-inf":
            case "-infinity":
                value = float.NegativeInfinity;
                return true;
        }

        bool parsed = double.TryParse(text, NumberStyles.Float, Invariant, out double number)
            && double.IsFinite(number);
        value = (float)number;
        return parsed;
    }

    private static string FormatSyncFloat(string text)
    {
        // Go widens float32 to float64 before choosing its shortest fixed-point spelling.
        double value = float.Parse(text, NumberStyles.Float, Invariant);
        if (double.IsNaN(value)) return "NaN";
        if (double.IsPositiveInfinity(value)) return "+Inf";
        if (double.IsNegativeInfinity(value)) return "-Inf";

        string shortest = value.ToString("R", Invariant);
        int marker = shortest.IndexOf('E');
        if (marker < 0)
            return shortest;

        int exponent = int.Parse(shortest.AsSpan(marker + 1), SignedInteger, Invariant);
        string sign = shortest[0] == '-' ? "-" : "";
        var mantissa = shortest.AsSpan(sign.Length, marker - sign.Length);
        int point = mantissa.IndexOf('.');
        string digits = point < 0 ? mantissa.ToString() : string.Concat(mantissa[..point], mantissa[(point + 1)..]);
        int position = (point < 0 ? mantissa.Length : point) + exponent;
        if (position <= 0)
            return sign + "0." + new string('0', -position) + digits;
        if (position >= digits.Length)
            return sign + digits + new string('0', position - digits.Length);
        return sign + digits.Insert(position, ".");
    }

    private static bool ReadPair(string value, string previous, out string effective)
    {
        var fields = value.Split(',', StringSplitOptions.TrimEntries);
        var values = new int[2];
        if (fields.Length >= values.Length && fields.All(field => field.Length != 0))
        {
            // An error partway through a complete array keeps the remaining previous values.
            var priorFields = previous.Split(',', StringSplitOptions.TrimEntries);
            for (int index = 0; index < Math.Min(values.Length, priorFields.Length); index++)
                int.TryParse(priorFields[index], SignedInteger, Invariant, out values[index]);
        }

        bool valid = true;
        for (int index = 0; index < Math.Min(values.Length, fields.Length); index++)
        {
            if (fields[index].Length == 0)
                continue;
            if (!long.TryParse(fields[index], SignedInteger, Invariant, out long field))
            {
                valid = false;
                break;
            }
            values[index] = unchecked((int)field);
        }
        effective = string.Create(Invariant, $"{values[0]}, {values[1]}");
        return valid;
    }
}
