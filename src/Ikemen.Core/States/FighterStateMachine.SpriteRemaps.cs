using System;
using System.Collections.Generic;
using Ikemen.Core.Animation;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.States;

// Ikemen GO v1.0.0 compiler_functions.go remapSprite, bytecode.go remapSprite.Run and char.go Char.load.
// See ../THIRD-PARTY-NOTICES.txt.
public sealed partial class FighterStateProgram
{
    internal Dictionary<string, Dictionary<SpriteNumber, SpriteNumber>> SpriteRemapPresets { get; } =
        new(StringComparer.Ordinal);

    private void ReadSpriteRemapPresets(IEnumerable<CharacterSection> sections, string language)
    {
        foreach (var section in sections)
        {
            if ((section.Name != "remappreset " && section.Name != language + ".remappreset ") ||
                section.AuthoredSubname.Length == 0) continue;
            if (!SpriteRemapPresets.TryGetValue(section.AuthoredSubname, out var preset))
            {
                preset = new();
                SpriteRemapPresets.Add(section.AuthoredSubname, preset);
            }
            foreach (var entry in section.Values.Values)
            {
                string[] source = entry.Key.Split(',');
                if (source.Length != 2) continue;
                string[] destination = entry.Text.Split(',');
                preset[new(CharacterIni.ReadInteger(source[0]), CharacterIni.ReadInteger(source[1]))] =
                    new(CharacterIni.ReadInteger(destination[0]),
                        destination.Length > 1 ? CharacterIni.ReadInteger(destination[1]) : 0);
            }
        }
    }
}

public sealed partial class FighterStateMachine
{
    private SpriteNumberRemaps? spriteRemaps;

    // bytecode.go SpriteVar refreshes a shallow copy of the current animation.
    // The current SFF owner is independent of the AIR owner and of paused drawing.
    internal IndexedSprite? ReadCurrentSprite()
    {
        if (Animation is not { } animation || spriteOwner.program.PaletteArchive is not { } archive)
            return null;

        var preview = animation.PreviewPresentation();
        // A zero-time final element does not replace the sprite in UpdateSprite.
        var sample = preview.Element is { Duration: 0 } ? animation.Presented : preview;
        if (SpriteNumberRemaps.Apply(spriteRemaps, sample)?.GetSpriteElement() is not
            { IsBlankSprite: false, Duration: not 0 } element || unchecked((ushort)element.Group) == ushort.MaxValue)
            return null;

        return archive.Value.Find(unchecked((ushort)element.Group), unchecked((ushort)element.Number));
    }

    private void ApplySpriteRemap(StateController controller)
    {
        var parameters = controller.Parameters;
        if (ResolveControllerTarget(parameters) is not { } target) return;
        if (parameters.GetValueOrDefault("reset")?.Invoke(this).Boolean == true)
            target.spriteRemaps = null;
        if (controller.SpriteRemapPreset is { } name && target.program.SpriteRemapPresets.TryGetValue(name, out var preset))
            (target.spriteRemaps ??= new()).ApplyPreset(preset);
        var source = ReadPair("source");
        if (parameters.ContainsKey("dest"))
        {
            var destination = ReadPair("dest");
            (target.spriteRemaps ??= new()).Set(source, destination);
        }
        // The controller forces a sprite update even when the newly selected animation is held by hit pause.
        if (target.Animation is { } animation)
        {
            animation.RefreshPresentation();
            target.SampleDrawSprite();
            target.pausedDrawing = null;
        }

        SpriteNumber ReadPair(string field) => new(
            parameters.GetValueOrDefault(field)?.Invoke(this).Integer ?? -1,
            parameters.GetValueOrDefault(field + ".number")?.Invoke(this).Integer ?? -1);
    }
}
