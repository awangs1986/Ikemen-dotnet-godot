// Ikemen GO v1.0.0 bytecode.go BgPalFX, stage.go Stage.tick and image.go PalFX.withStacked.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using Ikemen.Core.States;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.Combat;

/// <summary>The palette effects published for one draw of the 2D stage.</summary>
public sealed record StagePaletteFrame(FighterPaletteEffect? Global, IReadOnlyDictionary<int, FighterPaletteEffect?> Layers)
{
    private static readonly FighterPaletteEffect Neutral = new(default, new(256, 256, 256), 1, 0, false);

    [JsonIgnore]
    internal bool LayerDefaultsEnabled { get; init; }

    public FighterPaletteEffect? ForLayer(int index, bool subtract, FighterPaletteEffect? all, bool drawSubtract,
        bool hasBlendAlpha)
    {
        var local = ForLayer(index, subtract);
        if (all is null) return local;
        bool defaultLayer = !Layers.TryGetValue(index, out var layer) && LayerDefaultsEnabled;
        int? authored = defaultLayer ? -3 : layer.HasValue || Global.HasValue ? -2 : null;
        if (defaultLayer) local ??= Neutral with { InvertBlend = -3 };
        return FighterPaletteEffect.WithAll(local, all, drawSubtract, hasBlendAlpha, authored);
    }

    public FighterPaletteEffect? ForLayer(int index, bool subtract)
    {
        if (!Layers.TryGetValue(index, out var local))
            local = LayerDefaultsEnabled ? Neutral : null;
        if (local is not { } layer || Global is not { } global)
            return Global ?? (local == Neutral ? null : local);

        var add = subtract
            ? new(ClampSubtract(layer.Add.Red, global.Add.Red), ClampSubtract(layer.Add.Green, global.Add.Green),
                ClampSubtract(layer.Add.Blue, global.Add.Blue))
            : layer.Add.Add(global.Add);
        var mul = new PaletteEffectRgb(
            Multiply(layer.Multiply.Red, global.Multiply.Red, global.Add.Red),
            Multiply(layer.Multiply.Green, global.Multiply.Green, global.Add.Green),
            Multiply(layer.Multiply.Blue, global.Multiply.Blue, global.Add.Blue));
        return new(add, mul, layer.Color * global.Color, layer.Hue + global.Hue, layer.Invert != global.Invert)
            { InvertBlend = layer.Invert != global.Invert ? 3 : layer.InvertBlend };

        int Multiply(int own, int parent, int parentAdd) =>
            (subtract ? Math.Clamp(own - parentAdd, 0, 255) : own) * parent / 256;
        static int ClampSubtract(int own, int contribution) =>
            (int)Math.Clamp((long)own - Math.Abs((long)contribution), 0, 255);
    }
}

// Components omitted by ModifyBGCtrl use the original's IErr/NaN sentinels.
internal readonly record struct StagePaletteEdit(
    (int? Group, int? Number) Source, (int? Group, int? Number) Destination,
    (int? R, int? G, int? B) Add, (int? R, int? G, int? B) Multiply,
    (int? R, int? G, int? B, int? Period) SinAdd, (int? R, int? G, int? B, int? Period) SinMultiply,
    (int? Amplitude, int? Period) SinColor, (int? Amplitude, int? Period) SinHue,
    int? Invert, int? InvertBlend, float? Color, float? Hue)
{
    internal CharacterPalFxDefinition Apply(CharacterPalFxDefinition current, bool first) => current with
    {
        Add = new(Add.R ?? current.Add.Red, Add.G ?? current.Add.Green, Add.B ?? current.Add.Blue),
        Multiply = new(Multiply.R ?? current.Multiply.Red, Multiply.G ?? current.Multiply.Green,
            Multiply.B ?? current.Multiply.Blue),
        SinAdd = Rgb(SinAdd, current.SinAdd, first),
        SinMultiply = Rgb(SinMultiply, current.SinMultiply, first),
        SinColor = Scalar(SinColor, current.SinColor, first),
        SinHue = Scalar(SinHue, current.SinHue, first),
        Invert = Invert is { } value ? value != 0 : current.Invert,
        InvertBlend = InvertBlend ?? current.InvertBlend,
        Color = Color / 256 ?? current.Color,
        Hue = Hue / 512 ?? current.Hue,
    };

    // stage.go modifies the input period in place on the first matching id.
    // Only that controller sees a negative sign (and thus an inactive cycle).
    private static PaletteEffectRgbWave Rgb((int? R, int? G, int? B, int? Period) edit,
        PaletteEffectRgbWave current, bool first)
    {
        int side = first && edit.Period < 0 ? -1 : 1;
        var old = current.Amplitude;
        return new(new(edit.R * side ?? old.Red, edit.G * side ?? old.Green, edit.B * side ?? old.Blue),
            edit.Period is { } period ? Cycle(period, first) : current.Period);
    }

    private static PaletteEffectScalarWave Scalar((int? Amplitude, int? Period) edit,
        PaletteEffectScalarWave current, bool first)
    {
        // The scalar pair is tested by amplitude only: a missing second
        // component stores the disabled sentinel rather than retaining a cycle.
        if (edit.Amplitude is not { } amplitude) return current;
        return new(first && edit.Period < 0 ? -amplitude : amplitude, Cycle(edit.Period ?? 0, first));
    }

    private static int Cycle(int value, bool first) => value < 0 ? first ? 0 : -value : value;
}

internal sealed class StagePalette(IReadOnlyList<int> backgroundIds, bool resetBackground, IndexedSpriteArchive? archive)
{
    private static readonly CharacterPalFxDefinition DefaultLayer =
        new(-1, 1, 0, default, new(256, 256, 256), default, default, default, default, false);

    private CharacterPalFx global = new(), all = new();
    private readonly CharacterPalFx?[] layers = new CharacterPalFx?[backgroundIds.Count];

    internal SpritePaletteMap? Mapping { get; private set; }

    internal void Remap((int Group, int Number) source, (int Group, int Number) destination)
    {
        if (archive is not null) Mapping = archive.RemapStagePalette(Mapping, source, destination);
    }

    internal StagePalette Copy()
    {
        var copy = new StagePalette(backgroundIds, resetBackground, archive)
        { global = global.Copy(), all = all.Copy(), Mapping = Mapping };
        for (int layer = 0; layer < layers.Length; layer++)
            copy.layers[layer] = layers[layer]?.Copy();
        return copy;
    }

    internal void Apply(int id, int index, CharacterPalFxDefinition effect)
    {
        if (id < 0 && index < 0)
        {
            global.Replace(effect);
            return;
        }

        for (int slot = 0; slot < backgroundIds.Count; slot++)
        {
            if (id >= 0 && backgroundIds[slot] != id) continue;
            if (index > 0)
            {
                index--;
                continue;
            }
            (layers[slot] ??= CreateLayer()).Replace(effect);
            if (index == 0) return;
        }
    }

    internal void ApplyControl(int slot, CharacterPalFxDefinition effect) =>
        (layers[slot] ??= CreateLayer()).Retune(effect);

    private CharacterPalFx CreateLayer()
    {
        var layer = new CharacterPalFx();
        if (resetBackground)
        {
            layer.Replace(DefaultLayer);
            layer.Step();
        }
        return layer;
    }

    internal FighterPaletteEffect? Global => global.Presented;
    internal FighterPaletteEffect? All => all.Presented;
    internal int AllTime => all.Presented.HasValue ? all.Remaining : 0;
    internal void SetAllDuration(int time) => all.Remaining = time;
    internal void ApplyAll(CharacterPalFxDefinition effect) => all.Replace(effect);
    // The time read sees the decremented counter, while drawing sees the last effective sample.
    internal int GlobalTime => global.Presented.HasValue ? global.Remaining : 0;

    internal void Step(bool stagePaused)
    {
        all.Step();
        global.Step();
        if (!stagePaused)
            foreach (var layer in layers) layer?.Step();
    }

    internal void ResetGlobal()
    {
        global = new();
        all = new();
    }

    internal void Reset(bool rewind)
    {
        ResetGlobal();
        if (!rewind) return;
        // A first script-enabled reset installs default layer effects too.
        // Disabling a later reset preserves the live palette and its defaults.
        resetBackground = true;
        Array.Clear(layers);
        Mapping = null;
    }

    internal StagePaletteFrame? Capture()
    {
        Dictionary<int, FighterPaletteEffect?>? samples = null;
        for (int index = 0; index < layers.Length; index++)
        {
            if (layers[index] is not { } layer || layer.Presented is null && global.Presented is null) continue;
            (samples ??= new()).Add(index, layer.Presented);
        }
        if (samples is null && global.Presented is null && all.Presented is null) return null;
        return new(global.Presented, new ReadOnlyDictionary<int, FighterPaletteEffect?>(samples ?? new()))
            { LayerDefaultsEnabled = resetBackground };
    }
}
