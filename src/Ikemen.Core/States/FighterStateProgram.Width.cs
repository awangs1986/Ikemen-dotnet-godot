// Ikemen GO v1.0.0 Width, Height and Depth controller parameter decoding.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal readonly record struct WidthOffsets(float Front, float Back);
internal sealed record CollisionExtentDefinition(CnsExpression[]? Edge, CnsExpression[]? Player, CnsExpression[]? Both);

public sealed partial class FighterStateProgram
{
    private CollisionExtentDefinition CompileCollisionExtent(string source, Section section, int state, string controller)
    {
        var edge = section.Get("edge");
        var player = section.Get("player");
        if (edge is not null || player is not null)
            return new(ReadExtent(edge), ReadExtent(player), null);
        var value = section.Get("value");
        var both = ReadExtent(value);
        if (both is null)
            throw new StateCompileException(new(value?.Source ?? source, value?.Line ?? section.Line,
                state, controller, "value", value?.Text ?? "", controller == "height" ? "Expected height value." : "Expected player, edge, or value."));
        return new(null, null, both);

        CnsExpression[]? ReadExtent(IniValue? field)
        {
            if (field is not { Text.Length: > 0 } item) return null;
            try
            {
                var values = NewExpressionCompiler(item.Text, section.Locals).CompileArguments();
                if (values.Length is < 1 or > 2)
                    throw new FormatException($"{controller} expects one or two extent values.");
                return values;
            }
            catch (FormatException error)
            {
                throw new StateCompileException(new(item.Source, item.Line, state, controller, item.Key, item.Text, error.Message));
            }
        }
    }
}
