// Ikemen GO v1.0.0 stage.go background playback, char.go background selection,
// and bytecode.go ModifyStageBG. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Text.Json.Serialization;
using Ikemen.Core.Animation;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

internal readonly record struct StageBackgroundLayer(int Id, bool Animated, int ActionNumber, Vector2 Delta,
    bool IsVideo = false)
{
    internal int LayerNumber { get; init; }
    internal int TileX { get; init; }
    internal int TileY { get; init; }
    internal Vector2 Start { get; init; }
    internal Vector2 InitialVelocity { get; init; }
    internal Vector2 Velocity { get; init; }
    internal Vector2 Position { get; init; }
    internal Vector2 DrawPosition { get; init; }
    internal ScreenpackBackgroundSine HorizontalSine { get; init; }
    internal ScreenpackBackgroundSine VerticalSine { get; init; }
    internal int SineParent { get; init; } = -1;
    internal float LinkScale { get; init; } = 1;
}

public readonly record struct StageBackgroundPoint(float X, float Y);

internal enum StageBackgroundAction { Visible, Enable, Animation, PositionSet, PositionAdd, VelocitySet, VelocityAdd, SinX, SinY, Palette, Remap, Null }

internal sealed record StageBackgroundControl(StageBackgroundAction Action, int Id, int Start, int End,
    int Loop, int Value, int[] Layers, float X, float Y)
{
    internal int Period { get; init; }
    internal int Offset { get; init; }
    internal bool PositionLink { get; init; }
    internal CharacterPalFxDefinition Palette { get; init; }
    internal (int Group, int Number) Source { get; init; }
    internal (int Group, int Number) Destination { get; init; }
    internal bool IsSine => Action is StageBackgroundAction.SinX or StageBackgroundAction.SinY;

    internal ScreenpackBackgroundSine Wave()
    {
        if (Period <= 0) return default;
        // BGCtrl uses a tick offset, not the plain sin.x/sin.y angle.
        // stage.go extracts the fractional part in single precision.
        float phase = (float)Offset / Period;
        int tick = (int)((phase - (int)phase) * Period);
        if (tick < 0) tick += Period;
        return new(X, Period, tick);
    }

    internal bool ActiveAt(int tick)
    {
        if (Start < 0 || tick < Start || Loop >= 0 && Start >= Loop) return false;
        return Loop > 0 ? (tick - Start) % Loop <= Math.Min(End, Loop) - Start : tick <= End;
    }
}

/// <summary>Script overrides for a stage layer at its authored DEF index.</summary>
public readonly record struct StageBackgroundLayerFrame(int? ActionNumber, int AnimationTicks,
    float? DeltaX, StageBackgroundTransparency? Transparency)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? DeltaY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StageBackgroundPoint? Start { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StageBackgroundPoint? LinearOffset { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StageBackgroundPoint? SineOffset { get; init; }
    public bool Enabled { get; init; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; init; }
    public int? PlaybackTicks { get; init; }

    // A live frame can retain the last bit lost when the two sine terms are
    // grouped in SineOffset. The legacy wire representation stays unchanged.
    internal StageBackgroundPoint? LinkedDrawOffset { get; init; }

    /// <summary>Resolve the sampled offsets; use the authored playback position if no linear sample was published.</summary>
    public StageBackgroundPoint ResolveMotion(StageBackgroundPoint fallback)
    {
        if (LinkedDrawOffset is { } ordered) return ordered;
        var point = LinearOffset ?? fallback;
        return SineOffset is { } sine ? new(point.X + sine.X, point.Y + sine.Y) : point;
    }
}

/// <summary>The animation's transparency override, applied before drawing the layer.</summary>
public readonly record struct StageBackgroundTransparency(ScreenpackBackgroundBlend Blend, int SourceAlpha, int DestinationAlpha);

internal sealed class StageBackgroundState
{
    private StageBackgroundControl[] controls;
    private readonly int[] controlledLayers;
    private readonly int[] sineLayers;
    private int groundLink;
    private Vector2 stagePosition, stageVelocity;
    private WavePlayback stageWave;
    internal StageBackgroundPoint CameraOffset { get; private set; }
    private WavePlayback?[] waves;
    private readonly record struct WavePlayback(ScreenpackBackgroundSine X, ScreenpackBackgroundSine Y,
        Vector2 OwnOffset = default, Vector2 LinkedOffset = default)
    {
        internal Vector2 DrawOffset => OwnOffset + LinkedOffset;

        // bgAction.action adds the local sine first. Stage.action then adds
        // the linked parent's contribution; in float32 these do not associate.
        internal Vector2 Sample(Vector2 linear) => linear + OwnOffset + LinkedOffset;

        internal StageBackgroundPoint? Correction(Vector2 linear)
        {
            if (LinkedOffset == Vector2.Zero) return null;
            var sample = Sample(linear);
            return sample == linear + DrawOffset ? null : new(sample.X, sample.Y);
        }

        internal WavePlayback Step(bool enabled, Vector2 linked)
        {
            var own = new Vector2(X.OffsetAt(0), Y.OffsetAt(0));
            return new(Next(X), Next(Y), own, linked);

            ScreenpackBackgroundSine Next(ScreenpackBackgroundSine wave) => !enabled || wave.Period <= 0
                ? wave : wave with { InitialTick = wave.InitialTick + 1 >= wave.Period ? 0 : wave.InitialTick + 1 };
        }
    }
    internal StageModelPlayback? Model { get; private set; }
    private readonly Lazy<AirActionTable>? actions;
    private StageBackgroundLayer[] layers;
    private LayerPlayback?[] playback;
    private readonly record struct LayerEdit(int? ActionNumber, int AnimationStartTick,
        float? DeltaX, float? DeltaY, StageBackgroundTransparency? Transparency,
        bool StartChanged = false, bool MotionChanged = false);

    private readonly record struct LayerPlayback(bool Enabled, int Ticks, bool Hidden = false);

    private Dictionary<int, LayerEdit> edits = new();
    private int stageTick = -1;
    private int controllerTick;

    internal StageBackgroundState(IReadOnlyList<StageBackgroundLayer> definition, Lazy<AirActionTable>? actions,
        IReadOnlyList<StageBackgroundControl> controls, StageModelManifest? model = null, int groundOffsetLink = -1)
    {
        Model = model is null ? null : new(model);
        layers = definition.ToArray();
        SetGroundLink(groundOffsetLink);
        this.actions = actions;
        this.controls = controls.ToArray();
        var dynamicSines = controls.Where(control => control.IsSine).SelectMany(control => control.Layers).ToHashSet();
        waves = new WavePlayback?[layers.Length];
        for (int i = 0; i < layers.Length; i++)
        {
            var layer = layers[i];
            if (dynamicSines.Contains(i) || layer.HorizontalSine.IsActive || layer.VerticalSine.IsActive ||
                layer.SineParent >= 0 && waves[layer.SineParent].HasValue)
                waves[i] = new(layer.HorizontalSine, layer.VerticalSine);
        }
        sineLayers = Enumerable.Range(0, layers.Length).Where(index => waves[index].HasValue).ToArray();
        controlledLayers = controls.Where(control => control.Action is not
                (StageBackgroundAction.Palette or StageBackgroundAction.Remap or StageBackgroundAction.Null))
            .SelectMany(control => control.Layers).Concat(sineLayers)
            .Concat(Enumerable.Range(0, layers.Length).Where(index => layers[index].IsVideo)).Distinct().ToArray();
        playback = new LayerPlayback?[layers.Length];
        foreach (int layer in controlledLayers) playback[layer] = new(true, -1);
    }

    internal StageBackgroundState Copy()
    {
        var copy = (StageBackgroundState)MemberwiseClone();
        copy.layers = (StageBackgroundLayer[])layers.Clone();
        copy.edits = new(edits);
        copy.Model = Model?.Copy();
        copy.controls = (StageBackgroundControl[])controls.Clone();
        copy.playback = (LayerPlayback?[])playback.Clone();
        copy.waves = (WavePlayback?[])waves.Clone();
        return copy;
    }

    internal void SetGroundLink(int id) =>
        groundLink = id < 0 ? -1 : Array.FindIndex(layers, layer => layer.Id == id);

    internal int ScriptTime => controllerTick;
    internal int CountLayers(int id) => id < 0 ? layers.Length : layers.Count(layer => layer.Id == id);

    internal StageBackgroundLayer? Find(int id, int index)
    {
        if ((uint)index >= (uint)layers.Length) return null;
        foreach (var layer in layers)
            if ((id < 0 || layer.Id == id) && index-- == 0)
                return layer;
        return null;
    }

    internal IReadOnlyDictionary<int, StageBackgroundLayerFrame>? Capture()
    {
        if (edits.Count == 0 && controlledLayers.Length == 0) return null;
        var snapshot = new Dictionary<int, StageBackgroundLayerFrame>();
        foreach (int layer in edits.Keys) Sample(layer);
        foreach (int layer in controlledLayers)
            if (!snapshot.ContainsKey(layer)) Sample(layer);
        return new ReadOnlyDictionary<int, StageBackgroundLayerFrame>(snapshot);

        void Sample(int layer)
        {
            var edit = GetEdit(layer);
            var current = playback[layer];
            var data = layers[layer];
            snapshot.Add(layer, new(edit.ActionNumber, Math.Max(0, AnimationClock(layer) - edit.AnimationStartTick),
                edit.DeltaX, edit.Transparency)
            {
                DeltaY = edit.DeltaY, Enabled = current?.Enabled ?? true, Hidden = current?.Hidden ?? false,
                PlaybackTicks = current?.Ticks,
                Start = edit.StartChanged ? new StageBackgroundPoint(data.Start.X, data.Start.Y) : null,
                LinearOffset = edit.MotionChanged || waves[layer].HasValue
                    ? new StageBackgroundPoint(data.DrawPosition.X, data.DrawPosition.Y) : null,
                LinkedDrawOffset = waves[layer]?.Correction(data.DrawPosition),
                SineOffset = waves[layer] is { } wave ? new StageBackgroundPoint(wave.DrawOffset.X, wave.DrawOffset.Y) : null,
            });
        }
    }

    internal void Step(StagePalette palette)
    {
        stageTick++;
        Model?.Step(controllerTick);
        for (int i = 0; i < controls.Length; i++)
        {
            var control = controls[i];
            if (control.Start < 0 || control.Loop >= 0 && control.Start >= control.Loop) continue;
            // bgCtrlAction truncates the stored end, not just the current comparison.
            // A later ModifyBGCtrl changing only the loop must not undo the truncation.
            if (control.Loop > 0 && control.End > control.Loop)
                controls[i] = control = control with { End = control.Loop };
            if (!control.ActiveAt(controllerTick)) continue;
            // Null still occupies its authored position for ModifyBGCtrl: the first
            // matching sctrlid consumes the sign of a negative palette period.
            if (control.Action == StageBackgroundAction.Null) continue;
            if (control.Action == StageBackgroundAction.Remap)
            {
                // This targets the shared stage SFF, even if ctrlid selected no layers.
                palette.Remap(control.Source, control.Destination);
                continue;
            }
            if (control.Action == StageBackgroundAction.Palette)
            {
                foreach (int layer in control.Layers) palette.ApplyControl(layer, control.Palette);
                continue;
            }
            if (control.IsSine && control.Value == 0 && control.Period != 0)
                controls[i] = control = control with { Period = 0 };
            // positionlink on a controller also updates the stage's own bgAction,
            // once per command, even if its target list is empty or contains many layers.
            if (control.PositionLink) ApplyStageMotion(control);
            foreach (int index in control.Layers)
                ApplyControl(index, control);
        }
        stagePosition += stageVelocity;
        stageWave = stageWave.Step(true, default);
        var offset = stagePosition + stageWave.OwnOffset;
        // bgAction.action runs before character scripts. A script can replace
        // pos immediately, but the drawing offset has already been sampled.
        // Even a disabled background accumulates linear velocity.
        for (int i = 0; i < layers.Length; i++)
        {
            var layer = layers[i];
            if (layer.Velocity == Vector2.Zero && layer.DrawPosition == layer.Position) continue;
            var position = layer.Position + layer.Velocity;
            layers[i] = layer with { Position = position, DrawPosition = position };
        }
        // A linked BG borrows only the independent parent's sine contribution,
        // not its linear motion. Sample even while disabled, but hold the phase.
        foreach (int i in sineLayers)
        {
            var layer = layers[i];
            var linked = layer.SineParent >= 0 && waves[layer.SineParent] is { } parent
                ? parent.OwnOffset * layer.LinkScale : Vector2.Zero;
            waves[i] = waves[i]!.Value.Step(playback[i]?.Enabled != false, linked);
        }
        // Only the first matching layer contributes to ZOffsetLink, regardless
        // of its visibility. Use the sampled offset, never the authored start.
        if (groundLink >= 0)
        {
            var linear = layers[groundLink].DrawPosition;
            offset.Y += (waves[groundLink]?.Sample(linear) ?? linear).Y;
        }
        CameraOffset = new(offset.X, offset.Y);
        // Disabled layers freeze only AIR and sine phases.
        foreach (int layer in controlledLayers)
            if (playback[layer] is { Enabled: true } enabled)
                playback[layer] = enabled with { Ticks = enabled.Ticks + 1 };
    }

    // The original advances the controller clock after character scripts, using the updated pause.
    internal void TickControllers() => controllerTick++;

    internal void RewindAnimations()
    {
        stageTick = -1;
        controllerTick = 0;
        Model?.Rewind();
        stagePosition = stageVelocity = default;
        stageWave = default;
        CameraOffset = default;
        foreach (int layer in controlledLayers) playback[layer] = new(true, -1);
        foreach (int i in sineLayers) waves[i] = new(layers[i].HorizontalSine, layers[i].VerticalSine);
        // backGround.reset clears bgAction, reinstalls DEF velocity and
        // retains the mutable start coordinates, action, delta and draw style.
        for (int i = 0; i < layers.Length; i++)
            layers[i] = layers[i] with { Position = default, DrawPosition = default, Velocity = layers[i].InitialVelocity };
        foreach (int index in edits.Keys.ToArray())
            if (edits[index] is { ActionNumber: not null } edit)
                edits[index] = edit with { AnimationStartTick = 0 };
    }

    private void ApplyControl(int index, StageBackgroundControl control)
    {
        if (control.Action is StageBackgroundAction.Visible or StageBackgroundAction.Enable)
        {
            if (playback[index] is { } previous)
                playback[index] = control.Action == StageBackgroundAction.Enable
                    ? previous with { Enabled = control.Value != 0 }
                    : previous with { Hidden = control.Value == 0 };
            return;
        }

        if (control.Action == StageBackgroundAction.Animation)
        {
            // Stage.runBgCtrl calls changeAnim even for a static BG; unlike
            // ModifyStageBG it runs before anim.Action and ignores absent actions.
            // Restart every time the control fires, even for the same action.
            if (actions?.Value.Find(control.Value) is null) return;
            layers[index] = layers[index] with { ActionNumber = control.Value };
            edits[index] = GetEdit(index) with
            {
                ActionNumber = control.Value,
                // A disabled layer presents sample zero on its next enabled tick.
                AnimationStartTick = AnimationClock(index) + 1,
            };
            return;
        }

        if (control.IsSine)
        {
            var wave = waves[index]!.Value;
            waves[index] = control.Action == StageBackgroundAction.SinX
                ? wave with { X = control.Wave() } : wave with { Y = control.Wave() };
            return;
        }
        var layer = layers[index];
        layers[index] = control.Action is StageBackgroundAction.VelocitySet or StageBackgroundAction.VelocityAdd
            ? layer with { Velocity = ApplyMotion(layer.Velocity, control) }
            : layer with { Position = ApplyMotion(layer.Position, control) };
        edits[index] = GetEdit(index) with { MotionChanged = true };
    }

    private void ApplyStageMotion(StageBackgroundControl control)
    {
        switch (control.Action)
        {
            case StageBackgroundAction.SinX: stageWave = stageWave with { X = control.Wave() }; break;
            case StageBackgroundAction.SinY: stageWave = stageWave with { Y = control.Wave() }; break;
            case StageBackgroundAction.VelocitySet or StageBackgroundAction.VelocityAdd:
                stageVelocity = ApplyMotion(stageVelocity, control);
                break;
            case StageBackgroundAction.PositionSet or StageBackgroundAction.PositionAdd:
                stagePosition = ApplyMotion(stagePosition, control);
                break;
        }
    }

    private static Vector2 ApplyMotion(Vector2 vector, StageBackgroundControl control)
    {
        bool increment = control.Action is StageBackgroundAction.PositionAdd or StageBackgroundAction.VelocityAdd;
        if (!float.IsNaN(control.X)) vector.X = increment ? vector.X + control.X : control.X;
        if (!float.IsNaN(control.Y)) vector.Y = increment ? vector.Y + control.Y : control.Y;
        return vector;
    }

    internal void ModifyControl(int id, (int? Start, int? End, int? Loop) time, int? value, int? period, int? offset,
        float x, float y, StagePaletteEdit palette)
    {
        bool first = true;
        // Script id is the controller's sctrlid, not its target BG id. Updating
        // a schedule does not execute it during the character pass.
        for (int i = 0; i < controls.Length; i++)
        {
            var current = controls[i];
            if (current.Id != id) continue;
            controls[i] = current with
            {
                Start = time.Start ?? current.Start, End = time.End ?? current.End, Loop = time.Loop ?? current.Loop,
                Value = value ?? current.Value, Period = period ?? current.Period, Offset = offset ?? current.Offset,
                X = float.IsNaN(x) ? current.X : x, Y = float.IsNaN(y) ? current.Y : y,
                Palette = current.Action == StageBackgroundAction.Palette ? palette.Apply(current.Palette, first) : current.Palette,
                Source = (palette.Source.Group ?? current.Source.Group, palette.Source.Number ?? current.Source.Number),
                Destination = (palette.Destination.Group ?? current.Destination.Group,
                    palette.Destination.Number ?? current.Destination.Number),
            };
            first = false;
        }
        Model?.ModifyByScriptId(id, time, value);
    }

    private int AnimationClock(int layer) => playback[layer]?.Ticks ?? stageTick;

    internal void Modify(StageBackgroundChange change, FighterStateMachine caller)
    {
        int id = change.Id?.Invoke(caller).Integer ?? -1;
        int index = change.Index?.Invoke(caller).Integer ?? -1;
        int[] selected = MatchingIndices(id, index);
        if (selected.Length == 0) return;

        // Evaluation follows controller field order. Later expressions see edits that earlier fields just applied.
        if (change.Action?.Invoke(caller).Integer is { } action)
        {
            bool exists = actions?.Value.Find(action) is not null;
            foreach (int layerIndex in selected)
            {
                var layer = layers[layerIndex];
                if (!layer.Animated) continue;
                var edit = GetEdit(layerIndex);
                int number = exists ? action : layer.ActionNumber;
                if (!exists && actions?.Value.Find(number) is null) continue;
                int start = exists ? AnimationClock(layerIndex) : edit.AnimationStartTick - 1;
                layers[layerIndex] = layer with { ActionNumber = number };
                // Stage action executes before characters. ModifyStageBG advances the active AIR once immediately.
                edits[layerIndex] = edit with { ActionNumber = number, AnimationStartTick = start };
            }
        }
        if (change.DeltaX?.Invoke(caller).Single is { } deltaX)
        {
            foreach (int layerIndex in selected)
            {
                var layer = layers[layerIndex];
                layers[layerIndex] = layer with { Delta = layer.Delta with { X = deltaX } };
                edits[layerIndex] = GetEdit(layerIndex) with { DeltaX = deltaX };
            }
        }
        if (change.DeltaY?.Invoke(caller).Single is { } deltaY)
        {
            foreach (int layerIndex in selected)
            {
                var layer = layers[layerIndex];
                layers[layerIndex] = layer with { Delta = layer.Delta with { Y = deltaY } };
                edits[layerIndex] = GetEdit(layerIndex) with { DeltaY = deltaY };
            }
        }
        Axis(change.PositionX, (layer, value) => layer with { Position = layer.Position with { X = value } });
        Axis(change.PositionY, (layer, value) => layer with { Position = layer.Position with { Y = value } });
        Axis(change.StartX, (layer, value) => layer with { Start = layer.Start with { X = value } }, start: true);
        Axis(change.StartY, (layer, value) => layer with { Start = layer.Start with { Y = value } }, start: true);
        if (change.Transparency is { } transparency)
        {
            var style = transparency.Evaluate(caller);
            foreach (int layerIndex in selected)
                edits[layerIndex] = GetEdit(layerIndex) with { Transparency = style };
        }
        Axis(change.VelocityX, (layer, value) => layer with { Velocity = layer.Velocity with { X = value } });
        Axis(change.VelocityY, (layer, value) => layer with { Velocity = layer.Velocity with { Y = value } });

        void Axis(CnsExpression? expression, Func<StageBackgroundLayer, float, StageBackgroundLayer> assign, bool start = false)
        {
            if (expression is null) return;
            // Unlike StageBGVar reads, ModifyStageBG writes unscaled stage units.
            float value = expression(caller).Single;
            foreach (int i in selected)
            {
                layers[i] = assign(layers[i], value);
                var edit = GetEdit(i);
                edits[i] = start ? edit with { StartChanged = true } : edit with { MotionChanged = true };
            }
        }
    }

    private LayerEdit GetEdit(int index) => edits.GetValueOrDefault(index);

    private int[] MatchingIndices(int id, int index)
    {
        var matches = new List<int>();
        for (int i = 0; i < layers.Length; i++)
        {
            if (id >= 0 && layers[i].Id != id) continue;
            if (index == 0) return [i];
            if (index < 0) matches.Add(i);
            else index--;
        }
        return matches.ToArray();
    }
}
