namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private sealed partial class Actor
    {
        internal void AdvanceAfterImages(int limit)
        {
            float scale = charScale / stageScale;
            var offset = StageSpriteOffset;
            State.AdvanceAfterImages(new(position.X * scale + offset.X, position.Y * scale + offset.Y, position.Z * scale),
                (State.PresentedFightFxScale ?? State.PresentedSpriteOwner.HomeLocalScale) / stageScale, stageScale, actedBeforeCollisions, limit);
        }
    }
}
