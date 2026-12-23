// Ikemen GO v1.0.0 bytecode.go depth.Run and char.go setDepth / setDepthEdge.
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal float DepthScale { get; set; } = 1;

    private CombatDepth authoredBodyDepth = new(3, 3);
    private CombatDepth bodyDepthOffset;
    private bool bodyDepthWritten, edgeDepthWritten;

    internal CombatDepth EdgeDepth { get; private set; }
    internal CombatDepth LocalStageDepthBounds => ScriptCamera is { } camera
        ? new(camera.DepthBounds.Top / LocalScale, camera.DepthBounds.Bottom / LocalScale) : default;

    internal CnsValue ReadStageDepthDistance(bool top, bool body, float scale)
    {
        var bounds = LocalStageDepthBounds;
        float distance = top ? MatchPosition.Z - bounds.Top : bounds.Bottom - MatchPosition.Z;
        if (body) distance -= top ? EdgeDepth.Top : EdgeDepth.Bottom;
        return CnsValue.Float(distance * scale);
    }

    internal CombatDepth BodyDepth
    {
        get
        {
            var baseDepth = authoredBodyDepth.Scale(HomeLocalScale / LocalScale);
            return new(baseDepth.Top + bodyDepthOffset.Top, baseDepth.Bottom + bodyDepthOffset.Bottom);
        }
    }

    private void ApplyDepth(CollisionExtentDefinition definition, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        float ratio = HomeLocalScale / target.HomeLocalScale;
        if (definition.Both is { } both)
        {
            var amount = Read(both);
            (target.bodyDepthOffset, target.EdgeDepth) = (amount, amount);
            target.bodyDepthWritten = target.edgeDepthWritten = true;
            return;
        }

        if (definition.Edge is { } edge)
        {
            target.EdgeDepth = Read(edge);
            target.edgeDepthWritten = true;
        }

        if (definition.Player is { } player)
        {
            target.bodyDepthOffset = Read(player);
            target.bodyDepthWritten = true;
        }

        CombatDepth Read(CnsExpression[] values) =>
            new(values[0](this).Single * ratio, values.Length > 1 ? values[1](this).Single * ratio : 0);
    }
}
