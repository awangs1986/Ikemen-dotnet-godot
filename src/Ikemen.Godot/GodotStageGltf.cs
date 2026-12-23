// Ikemen GO v1.0.0 model.go scene order and _OUTLINE_ATTRIBUTE.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ikemen.Core;

namespace Ikemen.Godot;

internal sealed record GodotStageGltf(byte[] Buffer, GodotStageGltf.ModelNode[] Nodes, GodotStageGltf.Clip[] Clips)
{
    internal const string SceneNodeIndex = "ikemenGodotStageNodeIndex";

    internal readonly record struct ModelNode(uint LayerMask, float OutlineWidth, bool HasOutlineAttribute, int Id);
    internal readonly record struct Clip(string Name, int LoopCount, bool Enabled);

    internal int BakeFps { get; private init; } = 60;

    private const uint GlbMagic = 0x46546c67;
    private const uint JsonChunk = 0x4e4f534a;
    private static readonly JsonArray Empty = new();

    internal static GodotStageGltf Load(ScreenpackAssets assets, string path)
    {
        byte[] source = assets.ReadResolved(path);
        bool binary = source.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(source) == GlbMagic;
        int chunkLength = 0;
        if (binary)
        {
            if (source.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(4)) != 2 ||
                BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(8)) != source.Length ||
                BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(16)) != JsonChunk)
                throw new InvalidDataException($"{path}: invalid glTF binary header.");
            chunkLength = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(12));
            if (chunkLength <= 0 || chunkLength > source.Length - 20)
                throw new InvalidDataException($"{path}: invalid glTF JSON chunk size.");
        }

        var jsonBytes = binary ? source.AsSpan(20, chunkLength) : source.AsSpan();
        var json = JsonNode.Parse(jsonBytes) as JsonObject ?? throw new InvalidDataException($"{path}: invalid glTF document.");
        EmbedDependencies(assets, path, json);
        var outlineMeshes = PackOutlineAttributes(json);
        var nodes = ArrangeSceneLayers(json, outlineMeshes);
        var clips = ReadArray(json, "animations").Select(animation => new Clip(animation?["name"]?.GetValue<string>() ?? "",
            (animation?["extras"] as JsonObject)?["loopCount"]?.GetValue<int>() ?? -1,
            (animation?["extras"] as JsonObject)?["enabled"]?.ToString() is not ("0" or "false"))).ToArray();
        byte[] encoded = JsonSerializer.SerializeToUtf8Bytes(json);
        return new(binary ? RebuildBinary(source, chunkLength, encoded) : encoded, nodes, clips)
        {
            BakeFps = BakeRate(json),
        };
    }

    // StepClock advances in 1/60 s, but a looping clip ending between
    // ticks can then sample half ticks (e.g. 4.125 s at 24 fps). Bake those
    // keys instead of interpolating across a bend in the source curve.
    private static int BakeRate(JsonObject json)
    {
        var accessors = ReadArray(json, "accessors");
        foreach (var animation in ReadArray(json, "animations"))
        {
            if ((animation?["extras"] as JsonObject)?["loopCount"]?.GetValue<int>() == 0) continue;
            double duration = 0;
            foreach (var sampler in ReadArray(animation, "samplers"))
            {
                if (sampler?["input"] is not JsonValue input || !input.TryGetValue<int>(out int i) ||
                    (uint)i >= accessors.Count || accessors[i]?["max"] is not JsonArray { Count: 1 } max ||
                    max[0] is not JsonValue end || !end.TryGetValue<double>(out double time) || !double.IsFinite(time)) continue;
                duration = Math.Max(duration, time);
            }
            double ticks = duration * 60;
            if (Math.Abs(ticks - Math.Floor(ticks) - .5) < .001) return 120;
        }
        return 60;
    }

    private static void EmbedDependencies(ScreenpackAssets assets, string path, JsonObject json)
    {
        foreach (string section in new[] { "buffers", "images" })
            foreach (var item in ReadArray(json, section))
            {
                string uri = item?["uri"]?.GetValue<string>() ?? "";
                if (uri.Length == 0 || uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                string reference = Uri.UnescapeDataString(uri).Replace('\\', '/');
                byte[] dependency = assets.ReadBeside(path, reference);
                string type = section == "buffers" ? "application/octet-stream" : Path.GetExtension(reference).ToLowerInvariant() switch
                {
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".webp" => "image/webp",
                    _ => "image/png",
                };
                item!["uri"] = $"data:{type};base64,{Convert.ToBase64String(dependency)}";
            }
    }

    private static HashSet<int> PackOutlineAttributes(JsonObject json)
    {
        var attributesByMesh = new HashSet<int>();
        if (json["meshes"] is not JsonArray meshes || json["accessors"] is not JsonArray accessors ||
            json["bufferViews"] is not JsonArray views) return attributesByMesh;
        var converted = new Dictionary<int, (int XY, int ZW)>();
        for (int mesh = 0; mesh < meshes.Count; mesh++)
            foreach (var primitive in ReadArray(meshes[mesh], "primitives"))
            {
                if (primitive?["attributes"] is not JsonObject attributes || attributes["_OUTLINE_ATTRIBUTE"] is not { } index ||
                    attributes.ContainsKey("TEXCOORD_2") || attributes.ContainsKey("TEXCOORD_3")) continue;
                int sourceIndex = index.GetValue<int>();
                if (!converted.TryGetValue(sourceIndex, out var pair))
                {
                    var source = accessors[sourceIndex]!;
                    if (source["componentType"]?.GetValue<int>() != 5126 || source["type"]?.GetValue<string>() != "VEC4" ||
                        source["sparse"] is not null || source["bufferView"] is not { } viewIndex) continue;
                    var view = views[viewIndex.GetValue<int>()]!.DeepClone();
                    view["byteStride"] ??= 16;
                    var axisPair = new JsonObject
                    {
                        ["bufferView"] = views.Count, ["componentType"] = 5126, ["count"] = source["count"]!.GetValue<int>(),
                        ["type"] = "VEC2", ["byteOffset"] = source["byteOffset"]?.GetValue<int>() ?? 0,
                    };
                    views.Add(view);
                    pair = (accessors.Count, accessors.Count + 1);
                    var zWeight = axisPair.DeepClone();
                    zWeight["byteOffset"] = axisPair["byteOffset"]!.GetValue<int>() + 8;
                    accessors.Add(axisPair);
                    accessors.Add(zWeight);
                    converted.Add(sourceIndex, pair);
                }
                // Godot imports these two auxiliary coordinates together as CUSTOM0.xyzw.
                attributes["TEXCOORD_2"] = pair.XY;
                attributes["TEXCOORD_3"] = pair.ZW;
                attributesByMesh.Add(mesh);
            }
        return attributesByMesh;
    }

    private static ModelNode[] ArrangeSceneLayers(JsonObject json, HashSet<int> outlined)
    {
        var nodes = ReadArray(json, "nodes");
        var result = new ModelNode[nodes.Count];
        for (int index = 0; index < nodes.Count; index++)
        {
            if (nodes[index] is not JsonObject node || node["mesh"] is not { } mesh) continue;
            if (node["extras"] is not JsonObject extras) node["extras"] = extras = new JsonObject();
            extras[SceneNodeIndex] = index;
            result[index] = new(0, extras["meshOutline"]?.GetValue<float>() ?? 0, outlined.Contains(mesh.GetValue<int>()),
                unchecked((int)(uint)(extras["id"]?.GetValue<double>() ?? 0)));
        }
        if (json["scenes"] is not JsonArray scenes || scenes.Count == 0)
            return result.Select(node => node with { LayerMask = 2 }).ToArray();

        var roots = new List<int>();
        var rootSet = new HashSet<int>();
        for (int scene = 0; scene < Math.Min(scenes.Count, 2); scene++)
        {
            var visited = new HashSet<int>();
            foreach (var root in ReadArray(scenes[scene], "nodes"))
            {
                int index = root!.GetValue<int>();
                if (rootSet.Add(index)) roots.Add(index);
                Walk(index, scene, visited);
            }
        }
        json["scene"] = 0;
        scenes[0]!["nodes"] = new JsonArray(roots.Select(index => (JsonNode?)JsonValue.Create(index)).ToArray());
        return result;

        void Walk(int index, int scene, HashSet<int> visited)
        {
            if (!visited.Add(index)) return;
            var node = nodes[index];
            int layer = (node?["extras"] as JsonObject)?["layerNumber"]?.GetValue<int>() ?? scene;
            if (layer is >= -1 and <= 1 && (scene == 0 || layer == 1))
                result[index] = result[index] with { LayerMask = result[index].LayerMask | (1u << (layer + 1)) };
            foreach (var child in ReadArray(node, "children")) Walk(child!.GetValue<int>(), scene, visited);
        }
    }

    private static JsonArray ReadArray(JsonNode? json, string key) => json?[key] as JsonArray ?? Empty;

    private static byte[] RebuildBinary(byte[] source, int oldChunkLength, byte[] json)
    {
        int paddedLength = checked((json.Length + 3) & ~3);
        var tail = source.AsSpan(20 + oldChunkLength);
        byte[] packed = new byte[checked(20 + paddedLength + tail.Length)];
        source.AsSpan(0, 20).CopyTo(packed);
        BinaryPrimitives.WriteInt32LittleEndian(packed.AsSpan(8), packed.Length);
        BinaryPrimitives.WriteInt32LittleEndian(packed.AsSpan(12), paddedLength);
        json.CopyTo(packed.AsSpan(20));
        packed.AsSpan(20 + json.Length, paddedLength - json.Length).Fill((byte)' ');
        tail.CopyTo(packed.AsSpan(20 + paddedLength));
        return packed;
    }
}
