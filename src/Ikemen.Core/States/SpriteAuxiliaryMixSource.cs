// A fail-closed subset of the original GL33 sprite fragment ABI, not a GLSL compiler.
using System.Globalization;
using System;
using System.Text.RegularExpressions;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal readonly record struct SpriteAuxiliaryMixSource(CombatVector Constant, int Parameter)
{
    private const string Number = @"[+-]?\s*(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?";
    private const string Sample = @"texture\s*\(\s*tex1\s*,\s*texcoord\s*\)\s*\.\s*rgb";
    private static readonly Regex Comments = new(@"(?://[^\r\n]*|/\*[^*]*\*+(?:[^/*][^*]*\*+)*/)",
        RegexOptions.CultureInvariant, System.TimeSpan.FromSeconds(1));
    private static readonly Regex Pattern = new(
        @"\A\s*in\s+vec2\s+texcoord\s*;\s*out\s+vec4\s+FragColor\s*;
        \s*uniform\s+float\s+(?<slot>p(?:1[0-5]|[0-9]))\s*;
        \s*uniform\s+sampler2D\s+tex1\s*;
        \s*void\s+main\s*\(\s*\)\s*\{\s*
        (?:(?<local>vec3\s+auxiliary)\s*=\s*" + Sample + @"\s*;\s*)?
        FragColor\s*=\s*vec4\s*\(\s*mix\s*\(\s*vec3\s*\(\s*
        (?<r>" + Number + @")\s*,\s*(?<g>" + Number + @")\s*,\s*(?<b>" + Number + @")\s*\)\s*,\s*
        (?(local)auxiliary|" + Sample + @")\s*,\s*clamp\s*\(\s*\k<slot>\s*,\s*
        (?<lo>" + Number + @")\s*,\s*(?<hi>" + Number + @")\s*\)\s*\)\s*,\s*
        (?<alpha>" + Number + @")\s*\)\s*;\s*\}\s*\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace, System.TimeSpan.FromSeconds(1));

    internal static SpriteAuxiliaryMixSource? Read(string source)
    {
        // This grammar has no strings or preprocessor. Replacing comments with
        // spaces cannot join tokens and intentionally leaves unknown syntax rejected.
        if (source.Length > 16_384) return null;
        try
        {
            var match = Pattern.Match(Comments.Replace(source, " "));
            if (!match.Success || !Read("r", out float r) || !Read("g", out float g) || !Read("b", out float b) ||
                !Read("lo", out float lo) || lo != 0 || !Read("hi", out float hi) || hi != 1 ||
                !Read("alpha", out float alpha) || alpha != 1)
                return null;
            return new(new(r, g, b), int.Parse(match.Groups["slot"].Value.AsSpan(1), CultureInfo.InvariantCulture));

            bool Read(string group, out float value)
            {
                var literal = match.Groups[group].Value.Trim();
                if (literal[0] is '+' or '-') literal = literal[0] + literal[1..].TrimStart();
                value = 0;
                if (literal.IndexOfAny(['.', 'e', 'E']) < 0)
                {
                    // GLSL permits octal spellings, but they are not decimal
                    // coefficients. Reject instead of silently changing value.
                    var digits = literal.AsSpan(literal[0] is '+' or '-' ? 1 : 0);
                    if ((digits.Length > 1 && digits[0] == '0') ||
                        !int.TryParse(literal, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                        return false;
                }
                return float.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                    float.IsFinite(value);
            }
        }
        catch (RegexMatchTimeoutException) { return null; }
    }
}
