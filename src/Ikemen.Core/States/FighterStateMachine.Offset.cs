// Ikemen GO v1.0.0 bytecode.go Offset.Run, char.go offsetX / offsetY and actionPrepare.
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    // Offset is authored in the runner's local units and stored in shared match units.
    internal CombatVector RuntimeOffset { get; private set; }

    private void ApplyOffset(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        if (parameters.TryGetValue("x", out var x))
            target.RuntimeOffset = target.RuntimeOffset with { X = x(this).Single * LocalScale };
        if (parameters.TryGetValue("y", out var y))
            target.RuntimeOffset = target.RuntimeOffset with { Y = y(this).Single * LocalScale };
    }
}
