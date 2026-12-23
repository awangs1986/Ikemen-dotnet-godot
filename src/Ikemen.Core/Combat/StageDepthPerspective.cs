// Ikemen GO v1.0.0 LoadStage [Scaling] and System.updateZScale.
// See ../THIRD-PARTY-NOTICES.txt.
using Ikemen.Core.Content;

namespace Ikemen.Core.Combat;

internal sealed record StageDepthPerspective(float TopZ, float BottomZ, float TopScale, float BottomScale, float DepthToScreen)
{
    internal static StageDepthPerspective Default { get; } = new(0, 0, 1, 1, 1);

    internal static StageDepthPerspective Read(CharacterSection? info, CharacterSection? scaling)
    {
        if (scaling is null) return Default;
        var mugen = CharacterIni.ReadMugenVersion(info?.Get("mugenversion")?.Text);
        var ikemen = CharacterIni.ReadIkemenVersion(info?.Get("ikemenversion")?.Text);
        if (mugen.Major == 1 && ikemen.Major < 1) return Default;

        float Read(string key, float fallback) => StageNumber.Float(scaling, key, fallback);
        return new(Read("topz", 0), Read("botz", 0), Read("topscale", 1), Read("botscale", 1), Read("depthtoscreen", 1));
    }

    internal float ScaleAt(float positionZ, float localScale)
    {
        float top = TopZ / localScale, bottom = BottomZ / localScale;
        if (top == bottom) return 1;
        float progress = (positionZ - top) / (bottom - top);
        float scale = TopScale + progress * (BottomScale - TopScale);
        return scale <= 0 ? 0 : scale;
    }

    // System.drawposXYfromZ projects the character origin around the camera, then places the depth axis on Y.
    internal CombatVector Project(CombatVector gamePosition, float cameraCenter, float scale) =>
        new((gamePosition.X - cameraCenter) * scale + cameraCenter,
            gamePosition.Y * scale + gamePosition.Z * DepthToScreen, gamePosition.Z);
}
