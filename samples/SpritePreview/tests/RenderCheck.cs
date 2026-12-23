using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using Godot;
using Ikemen.Godot;
using Ikemen.Core.Combat;

public partial class RenderCheck : Node
{
    private static void Require(bool pass, string reason)
    {
        if (!pass) throw new Exception(reason);
    }

    public override async void _Ready()
    {
        try { await Run(); GetTree().Quit(); }
        catch (Exception problem) { GD.PushError(problem.ToString()); GetTree().Quit(1); }
    }

    private async Task CheckTransformSpriteWindow()
    {
        var view = new SubViewport
        {
            Size = new(32, 32), TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        AddChild(view);
        var stage = new Node2D { Position = new(4, 3) };
        view.AddChild(stage);
        using var texels = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8);
        texels.Fill(Colors.White);
        var body = new Sprite2D
        {
            Centered = false, Position = new(6, 7), Texture = ImageTexture.CreateFromImage(texels),
        };
        stage.AddChild(body);
        using var blend = new GodotFighterSpriteBlend(body);
        var pose = new FighterFrame(1, 0, 0, 0, 0, null, null, new(6, 7, 0), default, 1, 1, 1000, 0, true, [])
        {
            SpriteTransform = new(new(7, 6, 3, 2), 0, 2048, FighterSpriteProjection.Orthographic),
        };
        blend.Show(pose, 1, null);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using (var clipped = view.GetTexture().GetImage())
        {
            var scissor = new Rect2I(13, 12, 4, 4);
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                    Require((clipped.GetPixel(x, y).A > 0.5f) == scissor.HasPoint(new(x, y)),
                        $"TransformSprite clip mismatch at {x},{y}");
        }

        blend.Show(pose with { SpriteTransform = null }, 1, null);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var reset = view.GetTexture().GetImage();
        Require(reset.GetPixel(10, 10).A > 0.5f && reset.GetPixel(25, 25).A > 0.5f,
            "TransformSprite left a stale clip on the next pose");
        GD.Print("PASS TransformSprite window clips the fighter draw and clears with the next pose");
    }

    // These checks exercise Godot's importer and serialization without reading a viewport.
    private static void CheckNonRenderingImport(SpriteActionImporter importer, string root, string output, string copy)
    {
        var saved = importer.Reload(root, "chars/prism/prism.def", "preview.ini", 0, 2);
        var goodTexture = saved.Frames.GetFrameTexture("default", 0);
        Require(saved.Frames.GetFrameTexture("default", 1).GetInstanceId() == goodTexture.GetInstanceId(), "linked pixels use one Godot texture");
        var twice = importer.Reload(root, "chars/prism/prism.def", "preview.ini", 0, 2);
        Require(twice.Frames.GetFrameCount("default") == 4, "reload appends no frames");
        string resource = Path.Combine(output, "action.res");
        Require(ResourceSaver.Save(twice.Frames, resource) == Error.Ok, "save packed sprite resource");
        using var restored = ResourceLoader.Load<SpriteFrames>(resource, cacheMode: ResourceLoader.CacheMode.Ignore);
        var probeSprite = new Sprite2D();
        try
        {
            SpriteActionImporter.Present(probeSprite, restored, 1, new(160, 120));
            Require(probeSprite.Offset == new Vector2(-3, -1) && probeSprite.Texture?.GetWidth() == 4,
                "saved texture and axis survive reload");
        }
        finally { probeSprite.Free(); }
        foreach (string relative in new[] { "preview.ini", "chars/prism/prism.def", "chars/prism/prism.air", "chars/prism/prism.sff" })
        {
            var path = Path.Combine(copy, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(Path.Combine(root, relative), path);
        }
        string sff = Path.Combine(copy, "chars/prism/prism.sff");
        var bytes = File.ReadAllBytes(sff);
        // Remove the linked sprite from the SFF table. The original AIR still references it.
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), 1);
        File.WriteAllBytes(sff, bytes);
        try { importer.Reload(copy, "chars/prism/prism.def", "preview.ini", 0, 1); throw new Exception("absent sprite accepted"); }
        catch (InvalidDataException error)
        {
            Require(error.Message.Contains("prism.sff") && error.Message.Contains("0,1") && error.Message.Contains("prism.air:3"), error.Message);
        }
        Require(ReferenceEquals(twice, importer.Current), "missing SFF entry replaced last good output");
        File.WriteAllBytes(sff, bytes[..33]);
        try { importer.Reload(copy, "chars/prism/prism.def", "preview.ini", 0, 1); throw new Exception("truncated SFF accepted"); }
        catch (InvalidDataException error) { Require(error.Message.Contains("prism.sff"), error.Message); }
        Require(ReferenceEquals(twice, importer.Current), "truncated file replaced last good output");
        GD.Print("PASS shared texture, four-frame reload, serialized axes, and last-good fallback");
    }

    private async Task Run()
    {
        string[] args = OS.GetCmdlineUserArgs();
        if (args is ["sprite-transform-window"])
        {
            await CheckTransformSpriteWindow();
            return;
        }
        if (args.Length == 2 && args[0] == "sprite-transform-projection")
        {
            CheckTransformSpriteProjection(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "sprite-player-no")
        {
            CheckSpritePlayerPresentation(args[1], args[2]);
            return;
        }
        if (args is ["sprite-fight-fx", var fxRoot])
        {
            CheckFightFxSpritePresentation(fxRoot);
            return;
        }
        if (args is ["lifebar-air-present-only", var hudRoot, var actionCase])
        {
            CheckLifebarActionAir(hudRoot, actionCase);
            return;
        }
        if (args is ["lifebar-sound-present-only", var soundRoot, var soundCase])
        {
            CheckLifebarActionSound(soundRoot, soundCase);
            return;
        }
        if (args is ["lifebar-text-present-only", var captionRoot, var captionCase])
        {
            CheckLifebarActionText(captionRoot, captionCase);
            return;
        }
        if (args is ["lifebar-palfx-present-only", var paletteRoot, var paletteCase])
        {
            CheckLifebarActionPalFx(paletteRoot, paletteCase);
            return;
        }
        if (args is ["lifebar-own-air-present-only", var ownAirRoot, var ownAirCase])
        {
            CheckLifebarActionOwnAir(ownAirRoot, ownAirCase);
            return;
        }
        if (args is ["sprite-import-only", var importRoot, var importOutput])
        {
            Directory.CreateDirectory(importOutput);
            string scratch = Directory.CreateTempSubdirectory("sprite-headless-").FullName;
            try { CheckNonRenderingImport(new(), importRoot, importOutput, scratch); }
            finally { Directory.Delete(scratch, recursive: true); }
            return;
        }
        string root = args[0], output = args[1];
        Directory.CreateDirectory(output);
        var importer = new SpriteActionImporter();
        var view = new SubViewport { Size = new(320, 240), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(view);
        view.AddChild(new ColorRect { Color = Color.Color8(20, 28, 36), Size = new(320, 240) });
        var sprite = new Sprite2D();
        view.AddChild(sprite);
        foreach (var slot in new[] { 1, 2 })
        {
            var result = importer.Reload(root, "chars/prism/prism.def", "preview.ini", 0, slot);
            var cursor = result.Action.CreateCursor();
            for (int tick = 0; tick <= 6; tick++)
            {
                cursor.Advance();
                if ((tick & 1) != 0) continue;
                SpriteActionImporter.Present(sprite, result.Frames, cursor.Presented.ElementIndex, new(160, 120));
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = view.GetTexture().GetImage();
                Require(image.SavePng(Path.Combine(output, $"p{slot}-t{tick}.png")) == Error.Ok, "save rendered image");
            }
        }
        var copy = Directory.CreateTempSubdirectory("sprite-reload-").FullName;
        CheckNonRenderingImport(importer, root, output, copy);
        string dummy = Path.Combine(copy, "chars/trainingdummy");
        Directory.CreateDirectory(dummy);
        foreach (var file in Directory.EnumerateFiles(args[2], "trainingdummy.*"))
            File.Copy(file, Path.Combine(dummy, Path.GetFileName(file)));
        var real = importer.Reload(copy, "chars/trainingdummy/trainingdummy.def", "preview.ini", 0, 1);
        var legacyCursor = real.Action.CreateCursor();
        legacyCursor.Advance();
        SpriteActionImporter.Present(sprite, real.Frames, legacyCursor.Presented.ElementIndex, new(160, 120));
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var legacyImage = view.GetTexture().GetImage();
        Require(legacyImage.SavePng(Path.Combine(output, "trainingdummy.png")) == Error.Ok, "save legacy frame");
        var ui = GD.Load<PackedScene>("res://SpritePreview.tscn").Instantiate<Control>();
        AddChild(ui);
        var uiStatus = ui.FindChild("ImportStatus", true, false) as Label;
        Require(uiStatus?.Text.StartsWith("Palette Study") == true, "default developer scene imported demo DEF");
        ((LineEdit)ui.FindChild("GameRoot", true, false)).Text = Path.GetRelativePath(Directory.GetCurrentDirectory(), root);
        var uiPalette = (SpinBox)ui.FindChild("PaletteSlot", true, false);
        var load = ui.FindChildren("*", nameof(Button), true, false).Cast<Button>().First(b => b.Text == "载入 / 重载");
        for (int slot = 1; slot <= 2; slot++)
        {
            uiPalette.Value = slot;
            load.EmitSignal(BaseButton.SignalName.Pressed);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var screen = GetViewport().GetTexture().GetImage();
            Require(screen.SavePng(Path.Combine(output, $"preview-slot-{slot}.png")) == Error.Ok, "developer preview screenshot");
        }
        var picker = ui.FindChildren("*", nameof(FileDialog), true, false).Cast<FileDialog>()
            .First(d => d.FileMode == FileDialog.FileModeEnum.OpenFile);
        Directory.CreateDirectory(Path.Combine(copy, "save"));
        File.Copy(Path.Combine(root, "preview.ini"), Path.Combine(copy, "save/config.ini"));
        picker.EmitSignal(FileDialog.SignalName.FileSelected, Path.Combine(dummy, "trainingdummy.def"));
        Require(uiStatus!.Text.StartsWith("Training Dummy"), "selecting an external DEF in the developer scene: " + uiStatus.Text);
        ((SpinBox)ui.FindChild("PixelZoom", true, false)).Value = 2;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using (var screen = GetViewport().GetTexture().GetImage())
            Require(screen.SavePng(Path.Combine(output, "preview-trainingdummy.png")) == Error.Ok, "external character in developer preview");
        Directory.Delete(copy, recursive: true);
        GD.Print("PASS rendered eight controlled frames and independent Training Dummy, serialized shared textures/axes, retained last good import");
    }

    private void CheckTransformSpriteProjection(string root)
    {
        var definition = MatchDefinition.Load(root, "chars/kfm_zss/kfm_zss.def", "chars/kfm720/kfm720.def",
            "stages/kfm.def", "data/fight.def", motifDefinition: "data/ikemen1/system.def");
        var match = definition.Start(783);
        var frame = match.Step(new(match.NextFrame, default, default)).Player1;
        var art = definition.GetFighterArt(1);
        var air = art.Actions[0].CreateCursor();
        air.Advance();

        var view = new SubViewport { Size = new(256, 192) };
        AddChild(view);
        var stage = new Node2D { Position = new(64, 40), Scale = new(2, 2) };
        view.AddChild(stage);
        var body = new Sprite2D();
        stage.AddChild(body);
        using var blend = new GodotFighterSpriteBlend(body);

        var origin = new Vector2(24, 36);
        const float scale = .25f, focal = 128;
        var sample = frame with
        {
            Position = new(origin.X, origin.Y, 0), StageScale = 1, SpriteOffset = default, HitShakeDrawOffsetX = 0,
            SpriteStageScale = scale, DepthProjection = null, Facing = 1, DrawScale = null, DrawAngles = new(0, 0, 60),
            SpriteAirOffsetScale = null, ForeignAnimationSlot = null, ForeignSpriteSlot = null, PaletteEffect = null,
            Transparency = new(Ikemen.Core.Animation.AirBlend.Opaque, 255, 0), Presented = air.Presented with
            {
                Element = air.Presented.Element! with { OffsetX = 12, OffsetY = -4, FlipX = false, FlipY = false },
            },
        };
        var importer = new SpriteActionImporter();
        var warnings = new GodotFightSpriteWarnings();
        foreach (var mode in new[] { FighterSpriteProjection.Perspective, FighterSpriteProjection.Perspective2 })
        {
            var pose = sample with { SpriteTransform = new(default, 0, focal, mode) };
            importer.PresentForFight(body, art, pose, 1, warnings);
            blend.Show(pose, 1, null);
            var material = body.Material as ShaderMaterial ?? throw new Exception("Perspective did not reach the sprite shader");
            var expectedCenter = mode == FighterSpriteProjection.Perspective2 ? origin : new Vector2(32, 28);
            var uv = new Vector2(.75f, .25f);
            Vector2 local = body.Offset + body.Texture!.GetSize() * uv;
            Vector2 flat = origin + new Vector2(12, -4) * scale + new Vector2(local.X * .5f, local.Y) * scale;
            float depth = focal + local.X * scale * Mathf.Sqrt(3) / 2;
            Vector2 world = stage.GlobalTransform * (expectedCenter + (flat - expectedCenter) * focal / depth);
            var point = new Vector3(world.X, world.Y, 1);
            float inverseDepth = material.GetShaderParameter("inverse_w").AsVector3().Dot(point);
            var inverseU = material.GetShaderParameter("inverse_u").AsVector3();
            var inverseV = material.GetShaderParameter("inverse_v").AsVector3();
            Require(new Vector2(inverseU.Dot(point), inverseV.Dot(point)).IsEqualApprox(uv * inverseDepth) &&
                Mathf.IsEqualApprox(inverseDepth * depth, 1), $"{mode} shader plane used the wrong center, depth, or UV.");
            var range = material.GetShaderParameter("depth_range").AsVector2();
            Require(range == new Vector2(.5f, 32767.5f), "Perspective near/far planes did not follow viewport scale.");
        }

        importer.PresentForFight(body, art, sample, 1, warnings);
        blend.Show(sample, 1, null);
        Require(body.Material is null, "Orthographic pose left the previous perspective shader active.");

        const float zoom = 2.5f, shear = .5f;
        var shearOnly = new FighterSpriteTransform(default, shear, focal, FighterSpriteProjection.Orthographic);
        importer.PresentForFight(body, art, sample with { DrawAngles = null, SpriteTransform = shearOnly }, 1, warnings, zoom);
        Require(body.Transform.Y == new Vector2(-shear * zoom * scale, scale),
            "The live sprite did not apply the draw camera scale to its horizontal shear.");
        var ghost = new Sprite2D();
        stage.AddChild(ghost);
        var ghostPose = new AfterImageFrame(0, air.Presented.ElementIndex, 1, new(origin.X, origin.Y, 0), scale,
            1, 0, 0, default, default, 0) { SpriteTransform = shearOnly };
        importer.PresentAfterImage(ghost, art, art, ghostPose, 1, zoom);
        Require(ghost.Transform.Y.X == -shear * zoom * ghost.Transform.Y.Y,
            "The recorded sprite used a different camera scale for shear.");
        var projectedBody = sample with
        {
            SpriteTransform = new(new(1, 2, 3, 4), 0, focal, FighterSpriteProjection.Perspective2),
            Invisible = false, HideShadow = false, ShadowGround = origin.Y, ShadowOffset = 0, ShadowDepthOffset = 0,
            Presented = sample.Presented!.Value with
            {
                Element = sample.Presented.Value.Element! with { OffsetX = 0, OffsetY = 0 },
            },
        };
        importer.PresentForFight(body, art, projectedBody, 1, warnings, zoom);
        foreach (float yScale in new[] { .5f, -.5f })
        {
            var castLayer = new Node2D();
            stage.AddChild(castLayer);
            var shadows = new GodotFightShadows(castLayer, StageShadow.Default with { ScaleY = yScale }, importer: importer);
            shadows.Queue(projectedBody, body, zoom);
            shadows.Present();
            var shadow = castLayer.GetChild<Node2D>(0).GetChild<Node2D>(0);
            var mask = (ShaderMaterial)shadow.GetChild<Sprite2D>(0).Material;
            Require(mask.GetShaderParameter("projected").AsBool(), "Shadow mask lost inherited projection.");
            var bounds = mask.GetShaderParameter("projection_bounds").AsVector4();
            // With Y-only rotation, the two original shadow VS factors commute for Y,
            // while the signed V flip and X-dependent perspective denominator remain.
            var projectedCorners = new Vector2[4];
            var size = body.Texture!.GetSize();
            for (int corner = 0; corner < projectedCorners.Length; corner++)
            {
                var local = body.Offset + new Vector2((corner & 1) == 0 ? 0 : size.X, corner < 2 ? 0 : size.Y);
                float x = local.X * scale;
                float y = -local.Y * scale * yScale * Mathf.Abs(yScale);
                float focalInStage = focal / zoom;
                float factor = focalInStage / (focalInStage + x * Mathf.Sqrt(3) / 2);
                var anchor = new Vector2(origin.X, -origin.Y * yScale);
                projectedCorners[corner] = stage.ToGlobal(anchor + new Vector2(x * .5f, y) * factor);
            }
            var expectedBounds = new Vector4(projectedCorners.Min(corner => corner.X), projectedCorners.Min(corner => corner.Y),
                projectedCorners.Max(corner => corner.X), projectedCorners.Max(corner => corner.Y));
            Require((bounds - expectedBounds).Length() < .01f,
                $"Projected shadow mask used the wrong input Y scale at {yScale}: {bounds} vs {expectedBounds}.");

            using var reflection = new GodotFightReflection(castLayer,
                StageReflection.Disabled with { Intensity = 128, ScaleY = yScale }, importer);
            reflection.Present([(projectedBody, body)], 1, false, drawCameraScale: zoom);
            var reflectionNode = castLayer.GetChild<Node2D>(1).GetChild<Node2D>(0);
            var reflectionPass = (ShaderMaterial)reflectionNode.GetChild<Sprite2D>(1).Material;
            Require(reflectionPass.GetShaderParameter("projected").AsBool() &&
                !reflectionPass.GetShaderParameter("clip_enabled").AsBool(),
                "Reflection did not project independently of the body clip.");

            var shadowPosition = shadow.Position;
            var reflectionPosition = reflectionNode.Position;
            var clipped = projectedBody with
            {
                ShadowStyle = new FighterStageEffectStyle(null, null) { OffsetX = 5, OffsetY = -3, Window = new(13, 2, 3, 8) },
                ReflectionStyle = new FighterStageEffectStyle(null, null) { OffsetX = -4, OffsetY = 6, Window = new(3, 8, 13, 2) },
            };
            shadows.Queue(clipped, body, zoom);
            shadows.Present();
            reflection.Present([(clipped, body)], 1, false, drawCameraScale: zoom);
            var expectedClip = yScale > 0 ? new Vector4(70, 24, 90, 36) : new Vector4(70, 44, 90, 56);
            Require(shadow.Position.IsEqualApprox(shadowPosition + new Vector2(5, -3)) &&
                reflectionNode.Position.IsEqualApprox(reflectionPosition + new Vector2(-4, 6)),
                "Scripted offsets must shift each cast, never the body or its stage-relative clip.");
            foreach (var material in new[] { mask, (ShaderMaterial)reflectionNode.GetChild<Sprite2D>(1).Material })
                Require(material.GetShaderParameter("clip_enabled").AsBool() &&
                    material.GetShaderParameter("clip_bounds").AsVector4() == expectedClip,
                    $"Cast clip did not use ordered stage coordinates and Y sign at {yScale}.");
            shadows.Queue(projectedBody, body, zoom);
            shadows.Present();
            reflection.Present([(projectedBody, body)], 1, false, drawCameraScale: zoom);
            Require(!mask.GetShaderParameter("clip_enabled").AsBool() &&
                !((ShaderMaterial)reflectionNode.GetChild<Sprite2D>(1).Material).GetShaderParameter("clip_enabled").AsBool(),
                "A reused cast retained the previous frame's scripted window.");

            var fx = definition.FightVisuals ?? throw new Exception("Missing stock FightFX");
            var effect = fx.Actions[0].CreateCursor();
            effect.Advance();
            var image = new FighterCastArt(0, 1, 1, "f", scale, 1, effect.Presented) { EffectArt = fx };
            var altered = projectedBody with
            {
                ShadowStyle = new FighterStageEffectStyle(null, null) { Artwork = image },
                ReflectionStyle = new FighterStageEffectStyle(null, null) { Artwork = image },
            };
            var originalTexture = body.Texture!.GetInstanceId();
            var originalTransform = body.Transform;
            using var probe = new Sprite2D();
            importer.PresentForFight(probe, projectedBody with { FightFxArt = true, Presented = effect.Presented },
                _ => throw new Exception("FightFX cast unexpectedly used a character"), _ => 0, warnings, fightFx: fx);
            shadows.Queue(altered, body, zoom);
            shadows.Present();
            reflection.Present([(altered, body)], 1, false, drawCameraScale: zoom);
            var textureId = probe.Texture!.GetInstanceId();
            Require(textureId != originalTexture && shadow.GetChild<Sprite2D>(0).Texture?.GetInstanceId() == textureId &&
                reflectionNode.GetChild<Sprite2D>(1).Texture?.GetInstanceId() == textureId &&
                body.Texture.GetInstanceId() == originalTexture && body.Transform == originalTransform,
                "Cast passes must use the selected FightFX texture without replacing the fighter.");

            var blank = altered with
            {
                ShadowStyle = new FighterStageEffectStyle(null, null)
                    { Artwork = new(-2, 1, 1, "", scale, 1, null) },
                ReflectionStyle = null,
            };
            shadows.Queue(blank, body, zoom);
            shadows.Present();
            reflection.Present([(blank, body)], 1, false, drawCameraScale: zoom);
            Require(!shadow.Visible && reflectionNode.Visible &&
                reflectionNode.GetChild<Sprite2D>(1).Texture?.GetInstanceId() == originalTexture,
                "A blank shadow must not hide the reflection or retain last frame's override.");
        }
        GD.Print("PASS TransformSprite perspective centers, inverse UV, nonunit shear and independent cast projection");
    }

    private static void CheckFightFxSpritePresentation(string root)
    {
        var match = MatchDefinition.Load(root, "chars/kfm_zss/kfm_zss.def", "chars/kfm720/kfm720.def",
            "stages/kfm.def", "data/fight.def", motifDefinition: "data/ikemen1/system.def");
        var fx = match.FightVisuals ?? throw new Exception("Stock fight FX archive was not loaded");
        var fighterArt = match.GetFighterArt(1);
        var air = fx.Actions[0].CreateCursor();
        air.Advance();
        Require(air.Presented.Element is { Group: 0, Number: 0 }, "Stock f0 first visible element changed");
        var start = match.Start(783);
        var fighter = start.Step(new(start.NextFrame, default, default)).Player1;
        fighter = fighter with { Action = 0, Presented = air.Presented, FightFxArt = true };
        var importer = new SpriteActionImporter();
        var warnings = new GodotFightSpriteWarnings();
        using var body = new Sprite2D();
        using var own = new Sprite2D();
        using var trail = new Sprite2D();
        importer.PresentForFight(body, fighter, _ => throw new Exception("FX body resolved a player slot"), _ => 1,
            warnings, fightFx: fx);
        importer.PresentForFight(own, fighterArt, fighter with { FightFxArt = false }, 1, warnings);
        var saved = new AfterImageFrame(0, air.Presented.ElementIndex, 0, default, 1, 1, 0, 0,
            default, default, 0) { FightFxArt = true };
        importer.PresentAfterImage(trail, fighter.Slot, saved, _ => throw new Exception("FX trail resolved a player slot"),
            _ => 1, fightFx: fx);
        Require(body.Texture is not null && own.Texture is not null && trail.Texture is not null &&
                trail.Texture.GetInstanceId() == body.Texture.GetInstanceId() &&
                own.Texture.GetInstanceId() != body.Texture.GetInstanceId(), "Body/trail did not select the FX archive's 0,0");
        var ownArchive = fighterArt.Sprites ?? throw new Exception("Stock body archive was not loaded");
        var fxSprite = fx.Sprites.Find(0, 0) ?? throw new Exception("Stock FX 0,0 is missing");
        var ownSprite = ownArchive.Find(0, 0) ?? throw new Exception("Stock body 0,0 is missing");
        Require(fxSprite.Width != ownSprite.Width || fxSprite.Height != ownSprite.Height ||
                !fx.Sprites.Rgba(fxSprite, 0, null).SequenceEqual(ownArchive.Rgba(ownSprite, 1, null)),
                "Stock FX and body archives should provide different decoded art for 0,0");
        importer.PresentForFight(body, fighter, _ => throw new Exception("Absent FX fell back to a fighter"),
            _ => 1, warnings);
        Require(body.Texture is null, "Absent FX retained a stale texture");
        GD.Print("PASS fighter and recorded afterimage choose distinct stock FightFX SFF texture by archive");
    }

    private static void CheckSpritePlayerPresentation(string root, string output)
    {
        var definition = MatchDefinition.Load(root, "chars/kfm_zss/kfm_zss.def", "chars/kfm720/kfm720.def",
            "stages/kfm.def", "data/fight.def", motifDefinition: "data/ikemen1/system.def");
        var match = definition.Start(783);
        var frame = match.Step(new(match.NextFrame, default, default)).Player1;
        var art = definition.GetFighterArt(1);
        var air = art.Actions[0].CreateCursor();
        air.Advance();
        Require(air.Presented.Element is { Group: 0, Number: 0 }, "Stock first AIR element changed");
        var selected = air.Presented with { Element = air.Presented.Element! with { OffsetX = 12, OffsetY = -4 } };
        var sample = frame with
        {
            Action = 0, Presented = selected, ForeignAnimationSlot = null, ForeignSpriteSlot = 2,
            SpriteStageScale = .25f, SpriteAirOffsetScale = new(.5f, .75f),
            DrawScale = null, DrawAngles = null, DepthProjection = null,
        };

        var importer = new SpriteActionImporter();
        var warnings = new GodotFightSpriteWarnings();
        using var layer = new Node2D();
        var effects = new GodotExplodPresentation(layer, definition, 1, 1, warnings);
        var explod = new ExplodFrame(1, 1, 91, 0, false, air.Presented, default, 1, 1, new(1, 1, 1),
            1, 320, 0, 0, 0, 0, false);
        var firstSheet = art.Sprites!.Find(0, 0)!;
        var secondSheet = definition.GetFighterArt(2).Sprites!.Find(0, 0)!;
        Require((firstSheet.AxisX, firstSheet.AxisY) != (secondSheet.AxisX, secondSheet.AxisY),
            "Stock character sprite axes no longer distinguish Explod owners.");
        effects.Present([explod], new Vector2(320, 240));
        var effectNode = layer.GetChildren().OfType<Node2D>().Single(n => n.Name.ToString() != "FightShadows");
        var initial = effectNode.Position;
        effects.Present([explod with { ForeignSpriteSlot = 2 }], new Vector2(320, 240));
        var axisDelta = new Vector2(firstSheet.AxisX - secondSheet.AxisX, firstSheet.AxisY - secondSheet.AxisY);
        Require(effectNode.Position.IsEqualApprox(initial + effectNode.Transform.X * axisDelta.X + effectNode.Transform.Y * axisDelta.Y),
            "The existing Explod did not switch to the SFF owner's axes.");
        effects.Present([explod], new Vector2(320, 240));
        Require(effectNode.Position.IsEqualApprox(initial), "Resetting the Explod left a stale foreign sprite.");
        GD.Print("PASS independent Explod SFF axes on the same Godot draw instance and reset");
        using var body = new Sprite2D();
        using var directDonor = new Sprite2D();
        using var own = new Sprite2D();
        using var after = new Sprite2D();
        int sourceSlot = 0;
        MatchFighterArt ArtForSlot(int slot)
        {
            sourceSlot = slot;
            return definition.GetFighterArt(slot);
        }
        importer.PresentForFight(body, sample, ArtForSlot, _ => 1, warnings);
        Require(sourceSlot == 2, "Published sprite-owner resolution chose the AIR owner");
        importer.PresentForFight(directDonor, definition.GetFighterArt(2), sample, 1, warnings);
        importer.PresentForFight(own, art, sample, 1, warnings);
        Require(body.Texture is not null && directDonor.Texture is not null && own.Texture is not null &&
            body.Texture.GetInstanceId() == directDonor.Texture.GetInstanceId() &&
            body.Texture.GetInstanceId() != own.Texture.GetInstanceId(), "Wrong SFF became the Godot texture");
        Require(body.Transform.X.Length() == .25f, "Godot texture did not use the sprite-owner scale");
        var origin = sample.SpriteOrigin;
        var expected = new Vector2(origin.X + body.Transform.X.X * 6, origin.Y - body.Transform.Y.Y * 3);
        Require(body.Transform.Origin.IsEqualApprox(expected), "AIR offset did not use its independent coordinate scale");
        var pose = new AfterImageFrame(0, air.Presented.ElementIndex, 1, default, .25f, 1, 0, 0,
            default, default, 0) { ForeignSpriteSlot = 2, PaletteRemap = sample.PaletteRemap };
        importer.PresentAfterImage(after, 1, pose, definition.GetFighterArt, _ => 1);
        Require(after.Texture is not null && after.Texture.GetInstanceId() == body.Texture.GetInstanceId(),
            "Recorded AIR and SFF owners did not resolve the same Godot texture");
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            verdict = "pass", air = art.DefinitionPath, sff = definition.GetFighterArt(2).Sprites!.Source,
            body_slot = sourceSlot, body_scale = body.Transform.X.Length(), afterimage_uses_donor_texture = true,
        }));
        GD.Print("PASS published body and afterimage sprite-owner resolution and Godot texture scale");
    }

}
