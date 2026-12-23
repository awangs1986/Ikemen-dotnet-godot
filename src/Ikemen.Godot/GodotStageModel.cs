// Ikemen GO v1.0.0 model.go Stage.drawModel and Model.step.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Vector3f = System.Numerics.Vector3;

namespace Ikemen.Godot;

/// <summary>Composites the installed stage model into the same planes as the stage's sprite layers.</summary>
internal sealed class GodotStageModel
{
    private sealed record Plane(SubViewport Viewport, Camera3D Camera, TextureRect Surface);

    private readonly MatchStage stage;
    private readonly StageModelDefinition settings;
    private readonly Node3D transform;
    private readonly List<Plane> planes = new();
    private readonly List<Clip> clips = new();
    private readonly List<(MeshInstance3D Mesh, uint Layers, int Id)> modelMeshes = new();
    private readonly float tangent;
    private List<(MeshInstance3D Node, ArrayMesh Solid, ArrayMesh Lines)>? wireframeMeshes;
    private bool wireframe;
    private int previousTick = -1;
    private StageModelFrame? previousModel;

    internal bool ModelShadowsEnabled { get; }

    internal static GodotStageModel? Load(ScreenpackAssets assets, Control[] layers, MatchStage stage,
        StageModelDefinition settings, bool enabled, bool shadowsEnabled = true, int msaa = 0)
    {
        if (settings.Fov is <= 0 or >= 180 || settings.Near <= 0 || settings.Far <= settings.Near)
            throw new InvalidDataException($"{settings.Path}: invalid stage model camera.");
        var source = GodotStageGltf.Load(assets, settings.Path);
        using var document = new GltfDocument();
        using var state = new GltfState { HandleBinaryImageMode = GltfState.HandleBinaryImageModeEnum.EmbedAsUncompressed };
        var status = document.AppendFromBuffer(source.Buffer, "", state);
        if (status != Error.Ok) throw new InvalidDataException($"{settings.Path}: Godot could not read the stage model ({status}).");
        var scene = document.GenerateScene(state, source.BakeFps, trimming: false, removeImmutableTracks: false)
            ?? throw new InvalidDataException($"{settings.Path}: stage model generated no scene.");
        if (enabled) return new(layers, stage, settings, source, state, scene, shadowsEnabled, msaa);
        // Resolve and validate the glTF while keeping the detached scene off the draw path.
        scene.Free();
        return null;
    }

    private GodotStageModel(Control[] layers, MatchStage stage, StageModelDefinition settings,
        GodotStageGltf source, GltfState state, Node scene, bool shadowsEnabled, int msaa)
    {
        this.stage = stage;
        this.settings = settings;
        ModelShadowsEnabled = shadowsEnabled;
        tangent = MathF.Tan(settings.Fov * MathF.PI / 360);
        uint usedLayers = ApplyNodes(scene, source.Nodes, shadowsEnabled);
        BuildPlanes(layers, usedLayers, msaa);
        transform = new Node3D { Name = "StageModel", Scale = ToGodot(settings.Scale) };
        planes[0].Viewport.AddChild(transform);
        transform.AddChild(scene);
        AddClips(scene, state, source.Clips, stage.HasModelControls);
    }

    private uint ApplyNodes(Node scene, GodotStageGltf.ModelNode[] nodes, bool shadowsEnabled)
    {
        Shader? outlineShader = null;
        uint used = 0;
        var lights = scene.FindChildren("*", "Light3D", recursive: true, owned: false).OfType<Light3D>();
        if (scene is Light3D rootLight) lights = lights.Prepend(rootLight);
        foreach (var light in lights)
            light.ShadowEnabled = shadowsEnabled;
        // Scene generation replaces the importer mesh nodes. The returned tree
        // retains their extras even when the state's scene-node pointers are stale.
        var meshes = scene.FindChildren("*", "MeshInstance3D", recursive: true, owned: false).OfType<MeshInstance3D>();
        if (scene is MeshInstance3D rootMesh) meshes = meshes.Prepend(rootMesh);
        foreach (var mesh in meshes)
        {
            mesh.CastShadow = shadowsEnabled
                ? GeometryInstance3D.ShadowCastingSetting.On
                : GeometryInstance3D.ShadowCastingSetting.Off;
            if (!mesh.HasMeta("extras")) continue;
            var extras = mesh.GetMeta("extras").AsGodotDictionary();
            if (!extras.TryGetValue(GodotStageGltf.SceneNodeIndex, out var nodeIndex)) continue;
            int index = nodeIndex.AsInt32();
            var node = nodes[index];
            mesh.Layers = node.LayerMask;
            modelMeshes.Add((mesh, node.LayerMask, node.Id));
            used |= node.LayerMask;
            if (node.OutlineWidth <= 0) continue;
            outlineShader ??= new Shader { Code = OutlineShader };
            var material = new ShaderMaterial { Shader = outlineShader };
            // Stage.drawModel computes radians in float, then rounds the double
            // tangent product once, before applying the per-node width in drawNode.
            float drawFov = settings.Fov * MathF.PI / 180;
            float outlineConstant = (float)(.003 * Math.Tan(drawFov));
            material.SetShaderParameter("outline_width", node.OutlineWidth * outlineConstant);
            material.SetShaderParameter("outline_attribute", node.HasOutlineAttribute);
            material.SetShaderParameter("stage_scale", ToGodot(settings.Scale));
            mesh.MaterialOverlay = material;
        }
        return used;
    }

    internal void SetWireframe(bool enabled)
    {
        if (wireframe == enabled) return;
        if (wireframeMeshes is null)
        {
            // Keep the scene, cameras and animation tracks alive. Build one reusable
            // line resource per distinct mesh only when the debug shortcut is used.
            var cached = new Dictionary<ArrayMesh, ArrayMesh>();
            wireframeMeshes = new();
            foreach (var (mesh, _, _) in modelMeshes)
            {
                if (mesh.Mesh is not ArrayMesh solid) continue;
                if (!cached.TryGetValue(solid, out var lines))
                    cached.Add(solid, lines = LineMesh(solid));
                wireframeMeshes.Add((mesh, solid, lines));
            }
        }
        foreach (var (node, solid, lines) in wireframeMeshes)
        {
            var weights = new float[node.GetBlendShapeCount()];
            for (int i = 0; i < weights.Length; i++) weights[i] = node.GetBlendShapeValue(i);
            node.Mesh = enabled ? lines : solid;
            for (int i = 0; i < weights.Length; i++) node.SetBlendShapeValue(i, weights[i]);
        }
        wireframe = enabled;
    }

    private static ArrayMesh LineMesh(ArrayMesh solid)
    {
        var lines = new ArrayMesh { BlendShapeMode = solid.BlendShapeMode, CustomAabb = solid.CustomAabb };
        for (int i = 0; i < solid.GetBlendShapeCount(); i++) lines.AddBlendShape(solid.GetBlendShapeName(i));
        for (int surface = 0; surface < solid.GetSurfaceCount(); surface++)
        {
            using var arrays = solid.SurfaceGetArrays(surface);
            var shapes = solid.SurfaceGetBlendShapeArrays(surface);
            int slot = (int)Mesh.ArrayType.Index;
            var indices = solid.SurfaceGetArrayIndexLen(surface) > 0 ? arrays[slot].AsInt32Array()
                : Enumerable.Range(0, solid.SurfaceGetArrayLen(surface)).ToArray();
            // Godot glTF import reverses the winding of indexed triangles. Undo
            // that swap before pairing indices: Go model.go submits GL_LINES
            // over the authored stream, not the three edges of every triangle.
            if (solid.SurfaceGetPrimitiveType(surface) == Mesh.PrimitiveType.Triangles)
                for (int i = 0; i + 2 < indices.Length; i += 3)
                    (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
            if (indices.Length > 1 && (indices.Length & 1) != 0) Array.Resize(ref indices, indices.Length - 1);
            arrays[slot] = indices;
            lines.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays, shapes, flags: solid.SurfaceGetFormat(surface));
            lines.SurfaceSetMaterial(surface, solid.SurfaceGetMaterial(surface));
            lines.SurfaceSetName(surface, solid.SurfaceGetName(surface));
        }
        return lines;
    }

    private void BuildPlanes(Control[] layers, uint mask, int msaa)
    {
        if (mask == 0) mask = 2;
        var world = new World3D();
        for (int index = 0; index < layers.Length; index++)
        {
            uint layer = 1u << index;
            if ((layer & mask) == 0) continue;
            var view = new SubViewport
            {
                Name = "StageModelViewport", World3D = world, TransparentBg = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Size = new(2, 2),
            };
            GodotDesktopBootstrap.SetMsaa(view, msaa);
            var camera = new Camera3D { CullMask = layer, KeepAspect = Camera3D.KeepAspectEnum.Height, Current = true };
            layers[index].AddChild(view);
            view.AddChild(camera);
            var surface = new TextureRect
            {
                Name = "StageModelTexture", Texture = view.GetTexture(), MouseFilter = Control.MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            };
            layers[index].AddChild(surface);
            surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            planes.Add(new(view, camera, surface));
        }
    }

    private void AddClips(Node scene, GltfState state, GodotStageGltf.Clip[] authored, bool clipsAreControlled)
    {
        var imported = state.GetAnimations();
        foreach (var player in scene.FindChildren("*", "AnimationPlayer", recursive: true, owned: false).OfType<AnimationPlayer>())
        {
            player.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
            player.Stop(keepState: true);
            for (int index = 0; index < Math.Min(imported.Count, authored.Length); index++)
            {
                var clip = authored[index];
                string name = imported[index].ResourceName;
                if (!player.HasAnimation(name)) name = clip.Name;
                if (!player.HasAnimation(name)) continue;
                var animation = player.GetAnimation(name);
                clips.Add(new(index, player, name, (float)animation.Length, clip.LoopCount,
                    clipsAreControlled ? CaptureRest(player, animation) : [], clip.Enabled, BindRotations(player, animation)));
            }
        }
    }

    internal void Present(CombatFrame frame, float stageTop, Vector2 size)
    {
        if (size.X < 2 || size.Y < 2) return;
        float aspect = size.X / size.Y;
        float correction = stage.Height * aspect / stage.Width;
        var drawCamera = frame.DrawCamera;
        float zoom = Math.Max(drawCamera.Scale, .001f);
        float unitsPerCoordinate = tangent * -settings.Offset.Z / (stage.Height / 2f);
        float x = drawCamera.X + frame.Shake.X / zoom;
        float heightAboveCenter = stage.GroundLine - stage.Height / 2f;
        float y = -heightAboveCenter * (1 - zoom) / zoom;
        transform.Position = new(settings.Offset.X / zoom - x * unitsPerCoordinate,
            settings.Offset.Y + y * unitsPerCoordinate, settings.Offset.Z / zoom);

        // The original transforms the clip-space Y after the perspective divide.
        // An asymmetric near plane supplies that same vertical shift without moving geometry.
        float halfFrustum = settings.Near * tangent / correction;
        float clipShift = 1 - correction + correction * (settings.YShift * zoom + 2 * (stageTop + frame.Shake.Y) / stage.Height);
        var offset = new Vector2(0, -clipShift * halfFrustum);
        var pixels = new Vector2I((int)MathF.Round(size.X), (int)MathF.Round(size.Y));
        var tint = GodotFightBrightness.OpaqueTint(frame.SuperPauseBrightness ?? 1);
        foreach (var plane in planes)
        {
            if (plane.Viewport.Size != pixels) plane.Viewport.Size = pixels;
            plane.Camera.SetFrustum(halfFrustum * 2, offset, settings.Near, settings.Far);
            plane.Surface.SelfModulate = tint;
        }

        // A hidden Go node skips its own mesh draw, not the child subtree.
        // Change its camera layer mask, leaving child transforms and visibility intact.
        foreach (var (mesh, layers, id) in modelMeshes)
        {
            uint mask = frame.StageModel?.HiddenIds?.Contains(id) == true ? 0 : layers;
            if (mesh.Layers != mask) mesh.Layers = mask;
        }

        if (frame.StageModel is { } model)
        {
            if (ReferenceEquals(previousModel, model)) return;
            previousModel = model;
            foreach (var clip in clips)
                if ((uint)clip.Index < model.Clips.Count && model.Clips[clip.Index].Rest) clip.Rest();
            foreach (var clip in clips)
                if ((uint)clip.Index < model.Clips.Count && model.Clips[clip.Index].Sample is { } sample) clip.Sample(sample);
        }
        else
        {
            previousModel = null;
            int tick = frame.StageAnimationTicks;
            if (tick == previousTick) return;
            previousTick = tick;
            foreach (var clip in clips) clip.Present(tick);
        }
    }

    // AnimationPlayer's mixer can discard tiny rotations around rest, even for
    // one manual clip at full weight. Sample enabled node tracks directly.
    // Bone/sub-property tracks remain owned by the mixer.
    private readonly record struct Rotation(Node3D Node, Animation Clip, int Track);

    private static Rotation[] BindRotations(AnimationPlayer player, Animation animation)
    {
        var root = player.GetNode(player.RootNode);
        var result = new List<Rotation>();
        for (int track = 0; track < animation.GetTrackCount(); track++)
        {
            if (animation.TrackGetType(track) != Animation.TrackType.Rotation3D ||
                !animation.TrackIsEnabled(track) || animation.TrackGetKeyCount(track) == 0) continue;
            using var path = animation.TrackGetPath(track);
            if (path.GetSubNameCount() == 0 && root.GetNodeOrNull<Node3D>(path) is { } node && node is not Skeleton3D)
                result.Add(new(node, animation, track));
        }
        return result.ToArray();
    }

    private static Action[] CaptureRest(AnimationPlayer player, Animation animation)
    {
        var root = player.GetNode(player.RootNode);
        var restore = new List<Action>();
        for (int track = 0; track < animation.GetTrackCount(); track++)
        {
            using var trackPath = animation.TrackGetPath(track);
            using var nodePath = new NodePath(trackPath.GetConcatenatedNames());
            if (root.GetNodeOrNull<Node3D>(nodePath) is not { } node) continue;
            switch (animation.TrackGetType(track))
            {
                case Animation.TrackType.Position3D:
                    Vector3 position = node.Position;
                    restore.Add(() => node.Position = position);
                    break;
                case Animation.TrackType.Rotation3D:
                    Quaternion rotation = node.Quaternion;
                    restore.Add(() => node.Quaternion = rotation);
                    break;
                case Animation.TrackType.Scale3D:
                    Vector3 scale = node.Scale;
                    restore.Add(() => node.Scale = scale);
                    break;
                case Animation.TrackType.BlendShape when node is MeshInstance3D mesh && trackPath.GetSubNameCount() > 0:
                    int blend = mesh.FindBlendShapeByName(trackPath.GetSubName(0));
                    if (blend >= 0)
                    {
                        float weight = mesh.GetBlendShapeValue(blend);
                        restore.Add(() => mesh.SetBlendShapeValue(blend, weight));
                    }
                    break;
            }
        }
        return restore.ToArray();
    }

    private static Vector3 ToGodot(Vector3f vector) => new(vector.X, vector.Y, vector.Z);

    private sealed class Clip(int index, AnimationPlayer player, string name, float duration, int loopCount,
        Action[] restore, bool originallyEnabled, Rotation[] rotations)
    {
        private float time;
        private int loops, sampledTick;

        internal int Index => index;
        internal void Rest() { foreach (var channel in restore) channel(); }

        public void Present(int tick)
        {
            if (!originallyEnabled || duration <= 0) return;
            if (tick < sampledTick)
            {
                time = 0;
                loops = sampledTick = 0;
            }
            while (sampledTick < tick)
            {
                StepClock();
                sampledTick++;
            }
            Sample(time);
        }

        internal void Sample(float sample)
        {
            player.Stop(keepState: true);
            player.Play(name, customBlend: 0);
            float at = duration > 0 ? Math.Clamp(sample, 0, duration) : 0;
            player.Seek(at, update: true, updateOnly: true);
            foreach (var channel in rotations)
                channel.Node.Quaternion = channel.Clip.RotationTrackInterpolate(channel.Track, at);
        }

        // The stage clock rounds drift near a logic frame after processing loop boundaries.
        private void StepClock()
        {
            time += 1f / 60;
            while (time >= duration && (loopCount < 0 || loops < loopCount))
            {
                time -= duration;
                loops++;
            }
            double frame = 60d * time;
            double nearestFrame = Math.Round(frame);
            if (Math.Abs(frame - nearestFrame) < .001) time = (float)(nearestFrame / 60);
            time = Math.Min(time, duration);
        }
    }

    private const string OutlineShader = """
        shader_type spatial;
        render_mode unshaded, cull_front, skip_vertex_transform, shadows_disabled;

        uniform float outline_width;
        uniform bool outline_attribute;
        uniform vec3 stage_scale = vec3(1.0);

        void vertex() {
            vec4 point = MODEL_MATRIX * vec4(VERTEX, 1.0);
            vec3 normal_in_mesh = NORMAL;
            float weight = 1.0;
            if (outline_attribute && CUSTOM0.w > 0.0) {
                normal_in_mesh = CUSTOM0.xyz;
                weight = CUSTOM0.w;
            }
            vec3 world_normal = normalize((MODEL_NORMAL_MATRIX * normal_in_mesh) * stage_scale) * stage_scale;
            float distance_from_camera = length((CAMERA_POSITION_WORLD - point.xyz) / stage_scale);
            point.xyz += world_normal * (outline_width * weight * distance_from_camera);
            VERTEX = (VIEW_MATRIX * point).xyz;
        }

        void fragment() {
            ALBEDO = vec3(0.0);
        }
        """;
}
