// Ikemen GO v1.0.0 compiler_functions.go displayToClipboardSub, system.go printToConsole
// and common.go OldSprintf. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ikemen.Core.States;

internal sealed record ScriptConsoleMessage(string Template, int StringIndex, CnsExpression[] Arguments)
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private static readonly Regex Directives = new(@"%([+\-# 0]*)([0-9]*)(?:\.([0-9]*))?[hlL]?(.)?",
        RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking);

    internal string Format(FighterStateMachine fighter)
        => Format(Template, Evaluate(Arguments, fighter));

    // Go evaluates all params, including extras that do not have a corresponding verb.
    internal static CnsValue[] Evaluate(CnsExpression[] arguments, FighterStateMachine fighter) =>
        arguments.Select(argument => argument(fighter)).ToArray();

    internal static string Format(string template, CnsValue[] values)
    {
        int index = 0;
        return Directives.Replace(template, item =>
        {
            if (!item.Groups[4].Success) return "%!(NOVERB)";
            char verb = item.Groups[4].Value[0];
            if (verb == '%') return "%";
            if (verb is 'i' or 'u') verb = 'd';
            if (index >= values.Length) return $"%!{verb}(MISSING)";
            var value = values[index++];
            string flags = item.Groups[1].Value;
            int width = Digits(item.Groups[2].Value);
            // Go's %T reports the wrapper type directly, bypassing UndefinedFormatter.Format.
            if (double.IsNaN(value.Value))
                return verb == 'T' ? Pad("main.UndefinedFormatter", "", flags, width, zeroes: false) : "(Undefined)";
            int? precision = item.Groups[3].Success ? Digits(item.Groups[3].Value) : null;
            return FormatValue(value, verb, flags, width, precision);
        });
    }

    private static int Digits(string source) =>
        int.TryParse(source, NumberStyles.None, Culture, out int value) && value <= 1_000_000 ? value : 0;

    private static string FormatValue(CnsValue value, char verb, string flags, int width, int? precision)
    {
        char kind = char.ToLowerInvariant(verb);
        string prefix;
        string body;
        if (verb == 'T') return Pad(value.Floating ? "float32" : "int32", "", flags, width, zeroes: false);
        if (value.Floating && kind is 'v' or 'f' or 'e' or 'g')
        {
            float number = value.Single;
            prefix = float.IsNegative(number) ? "-" : flags.Contains('+') || float.IsInfinity(number) ? "+" :
                flags.Contains(' ') ? " " : "";
            string format = kind switch
            {
                'f' => $"F{precision ?? 6}",
                'e' => $"E{precision ?? 6}",
                'g' when precision is { } places => $"G{Math.Max(1, places)}",
                _ => "G"
            };
            body = float.IsInfinity(number) ? "Inf" : format == "G"
                ? ShortestMagnitude(MathF.Abs(number))
                : MathF.Abs(number).ToString(format, Culture);
            if (kind == 'e') body = Regex.Replace(body, @"([eE][+-])0([0-9]{2})$", "$1$2");
            if (char.IsLower(verb) && !float.IsInfinity(number)) body = body.ToLowerInvariant();
            return Pad(body, prefix, flags, width, zeroes: true);
        }

        if (!value.Floating && kind is 'v' or 'd' or 'b' or 'o' or 'x')
        {
            int number = value.Integer;
            int radix = kind switch { 'b' => 2, 'o' => 8, 'x' => 16, _ => 10 };
            prefix = number < 0 ? "-" : flags.Contains('+') ? "+" : flags.Contains(' ') ? " " : "";
            body = precision == 0 && number == 0 ? "" : Convert.ToString(Math.Abs((long)number), radix);
            if (precision is { } places) body = body.PadLeft(places, '0');
            if (verb == 'X') body = body.ToUpperInvariant();
            prefix += verb == 'O' ? "0o" : !flags.Contains('#') ? "" : kind switch
            {
                'b' => "0b", 'x' => verb == 'X' ? "0X" : "0x",
                'o' when !body.StartsWith('0') => "0", _ => ""
            };
            return Pad(body, prefix, flags, width, zeroes: precision is null);
        }

        if (!value.Floating && verb == 'c')
        {
            int code = value.Integer;
            string character = System.Text.Rune.TryCreate(code, out var rune) ? rune.ToString() : "\uFFFD";
            return Pad(character, "", flags, width, zeroes: false);
        }

        string type = value.Floating ? "float32" : "int32";
        string displayed = value.Floating ? value.Single.ToString("G", Culture).ToLowerInvariant() :
            value.Integer.ToString(Culture);
        return $"%!{verb}({type}={displayed})";
    }

    // Go's shortest %v and %g switch at exponent 6. Keep the shortest float32 digits
    // from .NET, which would still print fixed-point notation through exponent 8.
    private static string ShortestMagnitude(float magnitude)
    {
        string text = magnitude.ToString("G", Culture);
        if (magnitude < 1_000_000 || text.Contains('E')) return text;
        int point = text.IndexOf('.');
        int exponent = (point < 0 ? text.Length : point) - 1;
        string digits = text.Replace(".", "").TrimEnd('0');
        string mantissa = digits.Length == 1 ? digits : digits.Insert(1, ".");
        return mantissa + "E+" + exponent.ToString("D2", Culture);
    }

    private static string Pad(string body, string prefix, string flags, int width, bool zeroes)
    {
        int count = Math.Max(0, width - prefix.Length - body.Length);
        if (flags.Contains('-')) return prefix + body + new string(' ', count);
        return zeroes && flags.Contains('0') ? prefix + new string('0', count) + body :
            new string(' ', count) + prefix + body;
    }

    internal static string DecodeTemplate(string quoted)
    {
        try { return JsonSerializer.Deserialize<string>(quoted) ?? ""; }
        catch (JsonException)
        {
            // Older character files also use C escapes such as \x09 and \a.
            try { return Regex.Unescape(quoted[1..^1]); }
            catch (ArgumentException) { return ""; }
        }
    }
}

public sealed partial class FighterStateProgram
{
    private readonly Dictionary<string, int> scriptStringIndices = new(StringComparer.Ordinal);
    private readonly List<string> scriptStrings = [];

    private int InternScriptString(string text)
    {
        if (scriptStringIndices.TryGetValue(text, out int index)) return index;
        index = scriptStrings.Count;
        scriptStrings.Add(text);
        scriptStringIndices.Add(text, index);
        return index;
    }

    internal string? ReadScriptString(int index) =>
        (uint)index < (uint)scriptStrings.Count ? scriptStrings[index] : null;

    private ScriptConsoleMessage CompileConsoleMessage(string source, Section section, int number, string kind)
    {
        string template = CompileScriptTemplate(source, section, number, kind);
        var arguments = CompileScriptArguments(source, section, number, kind, section.CnsCompatibilityLine ?? section.ZssControllerEndLine) ?? [];
        return new(template, InternScriptString(template), arguments);
    }

    private static string CompileScriptTemplate(string source, Section section, int number, string kind)
    {
        var text = section.Get("text");
        if (text is null || text.Text.Length < 2 || text.Text[0] != '"' || text.Text[^1] != '"')
            throw new StateCompileException(new(source, text?.Line ?? section.Line, number, kind, "text", text?.Text ?? "",
                "Expected quoted script text."));

        return ScriptConsoleMessage.DecodeTemplate(text.Text);
    }

    private CnsExpression[]? CompileScriptArguments(string source, Section section, int number, string kind,
        int? controllerEndLine = null)
    {
        if (section.Get("params") is not { } field) return null;
        CnsExpression[] parameters;
        try { parameters = NewExpressionCompiler(field.Text, section.Locals).CompileArguments(); }
        catch (FormatException exception)
        {
            // The original compiles console arguments after reading the whole
            // controller. Keep the actual field line for authoring tools and
            // the controller cursor for compatibility reports.
            throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text, exception.Message)
            {
                CompatibilityLine = controllerEndLine,
            });
        }
        if (parameters.Length > 100)
            throw new StateCompileException(new(source, field.Line, number, kind, field.Key, field.Text,
                "Script text accepts at most 100 parameters."));
        return parameters;
    }
}
