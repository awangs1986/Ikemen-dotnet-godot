// Ikemen GO v1.0.0 stage.go bgCtrlAction/modifyBGCtrl3d and model.go Model.step.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Ikemen.Core.Combat;

internal enum StageModelControlAction { None, Visible, Animation }

internal sealed record StageModelControl(StageModelControlAction Action, int Start, int End, int Loop, int Value, int[] Ids,
    int ScriptId)
{
    internal bool ActiveAt(int tick)
    {
        if (Start < 0 || tick < Start || Loop >= 0 && Start >= Loop) return false;
        return Loop > 0 ? (tick - Start) % Loop <= Math.Min(End, Loop) - Start : tick <= End;
    }
}

internal readonly record struct StageModelClipDefinition(int Id, bool Enabled, float Length, int LoopCount);

internal sealed record StageModelManifest(StageModelControl[] Controls, HashSet<int> NodeIds, StageModelClipDefinition[] Clips)
{
    internal static StageModelManifest? Read(string root, string path, StageModelControl[] controls)
    {
        if (controls.Length == 0) return null;
        byte[] bytes = DesktopMotifFile.Read(root, path);
        ReadOnlyMemory<byte> json = bytes;
        if (bytes.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(bytes) == 0x46546c67)
        {
            if (bytes.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16)) != 0x4e4f534a)
                throw new InvalidDataException($"{path}: stage model has no glTF JSON chunk.");
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12));
            if (count > bytes.Length - 20) throw new InvalidDataException($"{path}: invalid glTF JSON chunk.");
            json = bytes.AsMemory(20, (int)count);
        }

        using var document = JsonDocument.Parse(json);
        JsonElement model = document.RootElement;
        var nodes = Children(model, "nodes").Select(node => ReadId(Property(node, "extras"))).ToHashSet();
        var accessors = Children(model, "accessors").ToArray();
        var clips = Children(model, "animations").Select(clip =>
        {
            var extras = Property(clip, "extras");
            float max = 0;
            foreach (var sampler in Children(clip, "samplers"))
            {
                var index = Property(sampler, "input");
                if (index.ValueKind != JsonValueKind.Number || !index.TryGetInt32(out int input) || (uint)input >= accessors.Length)
                    continue;
                // glTF requires min/max on each animation sampler input accessor.
                var end = Property(accessors[input], "max");
                if (end.ValueKind == JsonValueKind.Array && end.GetArrayLength() > 0 &&
                    end[0].ValueKind == JsonValueKind.Number && end[0].TryGetSingle(out float length) && float.IsFinite(length))
                    max = Math.Max(max, length);
            }
            var loop = Property(extras, "loopCount");
            var enabled = Property(extras, "enabled");
            return new StageModelClipDefinition(ReadId(extras),
                enabled.ToString() is not ("0" or "false" or "False"),
                max, loop.ValueKind == JsonValueKind.Number && loop.TryGetInt32(out int n) ? n : -1);
        }).ToArray();
        return new(controls, nodes, clips);

        static JsonElement Property(JsonElement value, string key) =>
            value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var property) ? property : default;
        static IEnumerable<JsonElement> Children(JsonElement value, string key)
        {
            var property = Property(value, key);
            return property.ValueKind == JsonValueKind.Array ? property.EnumerateArray().ToArray() : [];
        }
        static int ReadId(JsonElement extras)
        {
            var id = Property(extras, "id");
            return id.ValueKind == JsonValueKind.Number ? unchecked((int)(uint)id.GetDouble()) : 0;
        }
    }
}

/// <summary>A stage model pose sampled by Godot at the same tick as the other fight layers.</summary>
public sealed record StageModelFrame(IReadOnlySet<int>? HiddenIds, IReadOnlyList<StageModelClipFrame> Clips);
public readonly record struct StageModelClipFrame(float? Sample, bool Rest);

internal sealed class StageModelPlayback
{
    private readonly StageModelManifest manifest;
    private StageModelControl[] controls;
    private ClipState[] animations;
    private HashSet<int> hiddenIds = new();

    private record struct ClipState(bool Enabled, float Time = 0, int Loops = 0, float? Sample = null, bool Rest = false);

    internal StageModelPlayback(StageModelManifest manifest)
    {
        this.manifest = manifest;
        controls = (StageModelControl[])manifest.Controls.Clone();
        animations = InitialClips();
    }

    private ClipState[] InitialClips() => manifest.Clips.Select(clip => new ClipState(clip.Enabled, Rest: true)).ToArray();

    internal StageModelPlayback Copy()
    {
        var copy = (StageModelPlayback)MemberwiseClone();
        copy.controls = (StageModelControl[])controls.Clone();
        copy.animations = (ClipState[])animations.Clone();
        copy.hiddenIds = new(hiddenIds);
        return copy;
    }

    internal void Rewind()
    {
        animations = InitialClips();
        hiddenIds.Clear();
    }

    internal StageModelFrame Capture() => new(hiddenIds.Count == 0 ? null : new HashSet<int>(hiddenIds),
        Array.AsReadOnly(animations.Select(clip => new StageModelClipFrame(clip.Sample, clip.Rest)).ToArray()));

    internal void ModifyByScriptId(int id, (int? Start, int? End, int? Loop) time, int? value)
    {
        // ModifyBGCtrl matches the shared controller list by sctrlid; it does
        // not toggle animation objects immediately like ModifyBGCtrl3d.
        for (int i = 0; i < controls.Length; i++)
        {
            var control = controls[i];
            if (control.ScriptId == id)
                controls[i] = control with { Start = time.Start ?? control.Start, End = time.End ?? control.End,
                    Loop = time.Loop ?? control.Loop, Value = value ?? control.Value };
        }
    }

    internal void Modify(int id, (int? Start, int? End, int? Loop) time, int? value)
    {
        bool node = manifest.NodeIds.Contains(id);
        for (int index = 0; index < controls.Length; index++)
        {
            var control = controls[index];
            if (Array.IndexOf(control.Ids, id) < 0) continue;
            if (node)
                controls[index] = control with { Start = time.Start ?? control.Start, End = time.End ?? control.End,
                    Loop = time.Loop ?? control.Loop, Value = value ?? control.Value };
            // The original resets matching animation clocks even on a visibility controller;
            // an omitted value's sentinel is nonzero. Disabling here leaves the pose as-is.
            for (int i = 0; i < animations.Length; i++)
                if (manifest.Clips[i].Id == id)
                    animations[i] = animations[i] with { Time = 0, Loops = 0, Enabled = value != 0 };
        }
    }

    internal void Step(int tick)
    {
        foreach (var control in controls)
        {
            if (!control.ActiveAt(tick)) continue;
            if (control.Action == StageModelControlAction.Visible)
            {
                foreach (int id in control.Ids)
                    if (control.Value == 0) hiddenIds.Add(id);
                    else hiddenIds.Remove(id);
            }
            else if (control.Action == StageModelControlAction.Animation)
            {
                for (int i = 0; i < animations.Length; i++)
                {
                    if (Array.IndexOf(control.Ids, manifest.Clips[i].Id) < 0) continue;
                    ref var clip = ref animations[i];
                    if (control.Value != 0)
                        clip = clip with { Enabled = true, Time = 0, Rest = false };
                    else if (clip.Enabled)
                        clip = clip with { Enabled = false, Sample = null, Rest = true };
                }
            }
        }

        for (int i = 0; i < animations.Length; i++)
        {
            ref var clip = ref animations[i];
            if (!clip.Enabled) continue;
            var authored = manifest.Clips[i];
            clip.Time += 1f / 60;
            if (authored.Length is > 0 and < 0.000001f)
                clip.Time = Math.Min(clip.Time, authored.Length);
            else if (authored.Length > 0)
            {
                while (clip.Time >= authored.Length && (authored.LoopCount < 0 || clip.Loops < authored.LoopCount))
                {
                    clip.Time -= authored.Length;
                    clip.Loops++;
                }
            }
            double sample = 60d * clip.Time;
            double frame = Math.Round(sample);
            if (Math.Abs(sample - frame) < .001) clip.Time = (float)(frame / 60);
            if (authored.Length > 0) clip.Time = Math.Min(clip.Time, authored.Length);
            clip.Sample = clip.Time;
            clip.Rest = false;
        }
    }
}
