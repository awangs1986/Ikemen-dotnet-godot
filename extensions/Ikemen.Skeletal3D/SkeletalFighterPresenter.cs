using Godot;
using Ikemen.Core.Combat;

namespace Ikemen.Skeletal3D;

/// <summary>One independent puppet in a shared 2D battle layer. The layer controls stage zoom.</summary>
public sealed class SkeletalFighterPresenter
{
    private readonly SkeletalSkin skin;
    private readonly Node3D heading;
    private readonly Camera3D camera;
    private readonly AnimationPlayer player;
    private readonly Skeleton3D skeleton;
    private readonly Vector2 anchor;

    /// <summary>The parent 2D layer owns this sprite and its viewport. Its origin is the fighter's foot.</summary>
    public Sprite2D Image { get; }
    public string Clip { get; private set; } = "";
    public double ClipSeconds { get; private set; }

    public SkeletalFighterPresenter(Node2D layer, SkeletalSkin skin)
    {
        this.skin = skin;
        if (skin.TextureSize.X <= 0 || skin.TextureSize.Y <= 0 || !float.IsFinite(skin.OrthoHeight) || skin.OrthoHeight <= 0
            || !float.IsFinite(skin.CharacterUnitsPerModelUnit) || skin.CharacterUnitsPerModelUnit <= 0
            || !float.IsFinite(skin.RightYawDegrees) || !float.IsFinite(skin.LeftYawDegrees)
            || !(skin.GroundFraction >= 0 && skin.GroundFraction <= 1))
            throw new ArgumentException("A rig requires positive dimensions, scale and an on-texture ground point.", nameof(skin));

        var size = skin.TextureSize;
        anchor = new Vector2(size.X / 2f, size.Y * skin.GroundFraction);
        Image = new Sprite2D { Centered = false, Offset = -anchor, Visible = false,
            TextureFilter = CanvasItem.TextureFilterEnum.Linear };
        try
        {
            var viewport = new SubViewport { Size = size, TransparentBg = true, World3D = new World3D(),
                GuiDisableInput = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            Image.AddChild(viewport);
            heading = new Node3D();
            viewport.AddChild(heading);
            var model = skin.Model.Instantiate<Node3D>();
            heading.AddChild(model);
            player = model.GetNodeOrNull<AnimationPlayer>(skin.AnimationPlayerPath)
                ?? throw new ArgumentException($"Rig has no AnimationPlayer at {skin.AnimationPlayerPath}.");
            skeleton = model.GetNodeOrNull<Skeleton3D>(skin.SkeletonPath)
                ?? throw new ArgumentException($"Rig has no Skeleton3D at {skin.SkeletonPath}.");
            player.Autoplay = "";
            player.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
            player.PlaybackAutoCapture = false;
            player.Deterministic = true;

            camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal,
                KeepAspect = Camera3D.KeepAspectEnum.Height, Size = skin.OrthoHeight,
                Position = new Vector3(0, skin.OrthoHeight * (skin.GroundFraction - 0.5f), skin.OrthoHeight * 2),
                Current = true };
            viewport.AddChild(camera);
            viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-32, -25, 0), LightEnergy = 1.4f });
            viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 110, 0), LightEnergy = 0.65f });
            Image.Texture = viewport.GetTexture();
            layer.AddChild(Image);
        }
        catch
        {
            Image.Free();
            throw;
        }
    }

    /// <summary>Sample the same AIR element that a 2D sprite displays, at the end of the combat tick.</summary>
    public void Present(FighterFrame frame)
    {
        Image.Position = new Vector2(frame.Position.X, frame.Position.Y) * frame.StageScale;
        Image.Scale = Vector2.One * (skin.CharacterUnitsPerModelUnit * skin.OrthoHeight / skin.TextureSize.Y * frame.StageScale);
        if (frame.Presented is not { Element: not null } displayed)
        {
            Image.Visible = false;
            return;
        }
        if (!skin.Actions.TryGetValue(frame.Action, out var map) || !player.HasAnimation(map.Clip))
            throw new InvalidOperationException($"Fighter {frame.Slot}: missing clip binding for action {frame.Action}.");

        double seconds = map.SecondsAt(displayed, player.GetAnimation(map.Clip).Length);
        heading.RotationDegrees = new Vector3(0, frame.Facing < 0 ? skin.LeftYawDegrees : skin.RightYawDegrees, 0);
        if (Clip != map.Clip) player.Play(map.Clip, customBlend: 0);
        player.Seek(seconds, update: true, updateOnly: true);
        Clip = map.Clip;
        ClipSeconds = seconds;
        Image.Visible = true;
    }

    /// <summary>Project a posed joint into screen canvas coordinates for presentation tools.</summary>
    public Vector2 ProjectBoneToCanvas(string bone)
    {
        int index = skeleton.FindBone(bone);
        if (index < 0) throw new ArgumentException($"Unknown bone {bone}.", nameof(bone));
        var world = skeleton.ToGlobal(skeleton.GetBoneGlobalPose(index).Origin);
        return Image.GetGlobalTransformWithCanvas() * (camera.UnprojectPosition(world) - anchor);
    }
}
