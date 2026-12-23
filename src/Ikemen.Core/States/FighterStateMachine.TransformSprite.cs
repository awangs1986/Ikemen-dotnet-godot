// Ikemen GO v1.0.0 compiler_functions.go transformSprite, bytecode.go transformSprite.Run,
// and char.go actionPrepare and cueDraw. See ../THIRD-PARTY-NOTICES.txt.
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private const float DefaultFocalLength = 2048;
    private static readonly FighterSpriteTransform DefaultSpriteTransform =
        new(default, 0, DefaultFocalLength, FighterSpriteProjection.Orthographic);

    private FighterSpriteTransform spriteTransform = DefaultSpriteTransform;
    internal float ScriptXShear => spriteTransform.XShear;

    internal FighterSpriteTransform? SampleSpriteTransform(float stageScale, float depthScale = 1)
    {
        if (spriteTransform == DefaultSpriteTransform) return null;

        float windowScale = HomeLocalScale / stageScale * depthScale;
        var window = spriteTransform.Window;
        var focal = spriteTransform.FocalLength <= 0 ? DefaultFocalLength : spriteTransform.FocalLength;
        return spriteTransform with
        {
            Window = new(window.Left * windowScale * Facing, window.Top * windowScale,
                window.Right * windowScale * Facing, window.Bottom * windowScale),
            FocalLength = focal * LocalScale / stageScale,
        };
    }

    private void ApplySpriteTransform(StateController controller)
    {
        var parameters = controller.Parameters;
        var target = this;
        if (parameters.TryGetValue("redirectid", out var redirect))
        {
            int id = redirect(this).Integer;
            if (FindCharacterById(id) is not { } found)
            {
                Warn($"invalid RedirectID for TransformSprite: {id}");
                return;
            }
            target = found;
        }

        var window = controller.SpriteWindow;
        if (window.Length == 4)
        {
            float scale = LocalScale / target.LocalScale;
            var bounds = new FighterSpriteWindow(window[0](this).Single * scale, window[1](this).Single * scale,
                window[2](this).Single * scale, window[3](this).Single * scale);
            target.spriteTransform = target.spriteTransform with { Window = bounds };
        }
        else if (window.Length != 0)
            target.Warn("invalid TransformSprite window");

        if (parameters.TryGetValue("xshear", out var xshear))
        {
            float shear = xshear(this).Single;
            target.spriteTransform = target.spriteTransform with { XShear = shear };
        }

        // These two fields belong to the caller even when the window and shear are redirected.
        if (parameters.TryGetValue("focallength", out var focalLength))
        {
            float focal = focalLength(this).Single;
            spriteTransform = spriteTransform with { FocalLength = focal };
        }
        if (parameters.TryGetValue("projection", out var projection))
            spriteTransform = spriteTransform with { Projection = (FighterSpriteProjection)projection(this).Integer };
    }
}
