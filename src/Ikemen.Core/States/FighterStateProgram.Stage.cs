// Ikemen GO v1.0.0 compiler_functions.go ModifyStageBG and compiler.go paramTrans.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal sealed record StageBackgroundChange(CnsExpression? Id, CnsExpression? Index, CnsExpression? Action,
    CnsExpression? DeltaX, CnsExpression? DeltaY, CnsExpression? PositionX, CnsExpression? PositionY,
    CnsExpression? StartX, CnsExpression? StartY, StageTransparencyChange? Transparency,
    CnsExpression? VelocityX, CnsExpression? VelocityY);

internal sealed record StageTransparencyChange(CnsExpression Source, CnsExpression Destination)
{
    internal StageBackgroundTransparency Evaluate(FighterStateMachine caller) => new(ScreenpackBackgroundBlend.Add,
        Math.Clamp(Source(caller).Integer, 0, 255), Math.Clamp(Destination(caller).Integer, 0, 255));
}

public sealed partial class FighterStateProgram
{
    private StageBackgroundChange CompileStageBackgroundChange(string source, Section section, int number)
    {
        const string controller = "modifystagebg";
        var action = Optional("actionno");
        var deltaX = Arguments("delta.x")[0];
        var deltaY = Optional("delta.y");
        // The X packets can contain a second, compiled but unused expression.
        // Y always comes from its own field (compiler_functions.go / bytecode.go).
        var positionX = Arguments("pos.x")[0];
        var positionY = Optional("pos.y");
        var startX = Arguments("start.x")[0];
        var startY = Optional("start.y");
        var trans = section.Get("trans");
        var alpha = section.Get("alpha");
        if (alpha is not null && trans is null)
            throw Error("alpha", alpha.Text, alpha.Line, "Alpha requires a transparency mode.");
        var velocityX = Arguments("velocity.x")[0];
        var velocityY = Optional("velocity.y");
        if (action is null && deltaX is null && deltaY is null && positionX is null && positionY is null &&
            startX is null && startY is null && trans is null && velocityX is null && velocityY is null)
            throw Error("type", controller, section.Line, "Specify at least one stage background update.");

        StageTransparencyChange? transparency = null;
        if (trans is not null)
        {
            if (trans.Text.Trim().ToLowerInvariant() != "addalpha")
                throw Error("trans", trans.Text, trans.Line, "Unsupported stage background transparency mode.");
            var values = Arguments("alpha");
            transparency = new(values[0] ?? (_ => new(255)), values[1] ?? (_ => new(0)));
        }
        return new(Optional("id"), Optional("index"), action, deltaX, deltaY, positionX, positionY,
            startX, startY, transparency, velocityX, velocityY);

        CnsExpression? Optional(string key) => section.Get(key) is { } field
            ? CompileValue(field, number, controller, locals: section.Locals) : null;

        CnsExpression?[] Arguments(string key)
        {
            var field = section.Get(key);
            if (field is null) return [null, null];
            var args = CompilePosition(field, number, controller, section.Locals);
            if (args.Length > 2) throw Error(key, field.Text, field.Line, "Specify one or two values.");
            return [args[0], args.Length > 1 ? args[1] : null];
        }

        StateCompileException Error(string key, string text, int line, string message) =>
            new(new(source, line, number, controller, key, text, message));
    }
}
