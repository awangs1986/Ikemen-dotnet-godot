using Ikemen.Core.Content;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

// Stage DEF scalar ReadI32/ReadF32/ReadBool write only a nonempty first
// component. An explicitly supplied ",2" thus preserves the previous value.
// Keep the raw section for presence checks (tensionlow and autozoom) and
// multi-component fields, which follow different rules.
internal static class StageNumber
{
    private static string? First(CharacterSection? section, string key)
    {
        string? text = section?.Get(key)?.Text;
        if (string.IsNullOrEmpty(text)) return null;
        // CharacterIni already trimmed the complete value.
        int comma = text.IndexOf(',');
        return comma switch { -1 => text, 0 => null, _ => text[..comma].TrimEnd() };
    }

    internal static int Int(CharacterSection? section, string key, int fallback) =>
        First(section, key) is { } text ? CharacterIni.ReadInteger(text) : fallback;

    internal static float Float(CharacterSection? section, string key, float fallback) =>
        First(section, key) is { } text ? FighterStateProgram.ReadFloat(text) : fallback;
}
