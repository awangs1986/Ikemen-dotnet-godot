// Ikemen GO v1.0.0 compiler_functions.go storyboard. See THIRD-PARTY-NOTICES.txt.
namespace Ikemen.Core.States;

public sealed partial class FighterStateProgram
{
    private static string? CompileStoryboardPath(Section section, int state)
    {
        if (section.Get("path") is not { } path) return null;
        if (path.Text.Length < 2 || path.Text[0] != '"' || path.Text[^1] != '"')
            throw new StateCompileException(new(path.Source, path.Line, state, "storyboard", "path", path.Text,
                "Expected a quoted storyboard path."));
        return path.Text[1..^1];
    }
}
