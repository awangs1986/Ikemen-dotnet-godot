// Ikemen GO v1.0.0 compiler.go paramTrans and bytecode.go trans.Run.
using System;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateProgram
{
    private Func<FighterStateMachine, FighterTransparency>? CompileTransparency(Section section, int state, bool zss)
    {
        var type = section.Get("trans");
        var alpha = section.Get("alpha");
        if (type is null)
        {
            if (alpha is not null && zss)
                throw new StateCompileException(new(alpha.Source, alpha.Line, state, "trans", alpha.Key, alpha.Text,
                    "Alpha requires a trans type."));
            return null;
        }

        var (mode, source, destination) = type.Text.ToLowerInvariant() switch
        {
            "default" => ((AirBlend?)null, 255, 0),
            "none" => (AirBlend.Opaque, 255, 0),
            "add" => (AirBlend.Add, 255, 255),
            "add1" => (AirBlend.Add, 255, 128),
            "addalpha" => (AirBlend.Add, 255, 0),
            "sub" => (AirBlend.Subtract, 255, 255),
            "subadd" => (AirBlend.SubtractAdd, 255, 255),
            _ => ((AirBlend?)null, -1, 0)
        };

        if (source < 0)
        {
            if (zss)
                throw new StateCompileException(new(type.Source, type.Line, state, "trans", type.Key, type.Text,
                    "Invalid trans type."));
            // The pinned release defaults to tolerant CNS mode, which ignores an invalid type.
            return null;
        }

        CnsExpression? sourceExpression = null, destinationExpression = null;
        if (alpha is not null)
        {
            try
            {
                var pair = NewExpressionCompiler(alpha.Text, section.Locals, strictScript: zss)
                    .CompilePair(integerConstants: true);
                // Legacy sub still parses alpha before locking the blend to its defaults.
                if (mode != AirBlend.Subtract || UsesIkemenVersion)
                    (sourceExpression, destinationExpression) = pair;
            }
            catch (FormatException)
            {
                // paramTrans discards the expression error. stateParam leaves the key
                // unconsumed, so stateSec rejects it only under the strict ZSS policy.
                if (zss)
                    throw new StateCompileException(new StateDiagnostic(alpha.Source, alpha.Line, state, "trans",
                        alpha.Key, alpha.Text, "Unknown state controller parameter(s): alpha")
                        { CompatibilityLine = section.ZssControllerEndLine });
            }
        }
        return fighter => new(mode, Math.Clamp(sourceExpression?.Invoke(fighter).Integer ?? source, 0, 255),
            Math.Clamp(destinationExpression?.Invoke(fighter).Integer ?? destination, 0, 255));
    }
}
