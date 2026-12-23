// Ikemen GO v1.0.0 bytecode.go: lifebarAction.Run. See ../THIRD-PARTY-NOTICES.txt.
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private void RunLifebarAction(StateController controller)
    {
        var parameters = controller.Parameters;
        // getRedirectedChar scans all packets only when there is no redirect.
        if (parameters.ContainsKey("redirectid")) VisitScriptArgumentGroup(1);
        else VisitPackets();
        if (ResolveControllerTarget(parameters, "LifebarAction") is not { TeamSide: 1 or 2 } recipient) return;
        VisitPackets();

        bool top = Read("top", new(1)).Boolean;
        float multiplier = Read("timemul", new(1)).Single;
        int time = Read("time", new(-1)).Integer;
        int animation = Read("anim", new(-1)).Integer;
        // Go emits the sprite packet after the animation packet; a sprite clears the AIR selection.
        bool useCharacterArt = controller.LifebarUsesCharacterAnimation && !parameters.ContainsKey("spr");
        if (parameters.ContainsKey("spr")) animation = -1;
        int group = Read("spr", new(-1)).Integer;
        int number = Read("spr.number", new(0)).Integer;
        int soundGroup = Read("snd", new(-1)).Integer;
        int soundNumber = Read("snd.number", new(0)).Integer;
        int fontNumber = Read("font.no", new(-1)).Integer;
        int bank = Read("font.bank", new(-1)).Integer;
        int alignment = Read("font.align", new(int.MinValue)).Integer;
        // PalFX expressions are visited even on an art-only message. Only caption drawing uses their result.
        CharacterPalFxDefinition? palette = controller.LifebarPalette is { } readPalette
            ? readPalette(this)(new(-1, 1, 0, default, new(256, 256, 256), default, default, default, default, false))
            : null;
        // font.color is evaluated after PalFX; partial tuples default to opaque
        // white, not the fight layout's remaining channels. Clamp only at draw.
        bool hasColor = parameters.ContainsKey("font.color.r");
        LifebarActionFont? font = hasColor || fontNumber != -1 || bank != -1 || alignment != int.MinValue
            ? new(fontNumber, bank, alignment, hasColor,
                Read("font.color.r", new(255)).Integer, Read("font.color.g", new(255)).Integer,
                Read("font.color.b", new(255)).Integer, Read("font.color.a", new(255)).Integer)
            : null;
        int refresh = Read("refreshtype", new(2)).Integer;
        // Native plays the cue even when the action has no artwork or refreshes an existing message.
        if (soundGroup != -1 && soundNumber != -1)
            LifebarActions?.AddSound(new LifebarActionSound(soundGroup, soundNumber, controller.SoundPrefix));
        LifebarActions?.Add(recipient.TeamSide, new(group, number, animation, controller.LifebarCaption, useCharacterArt, font),
            top, time, multiplier, refresh, controller.LifebarCaption.Length != 0 ? palette : null,
            useCharacterArt ? recipient.RootCharacter.HomeArt : null);

        void VisitPackets()
        {
            foreach (int width in controller.LifebarArgumentWidths) VisitScriptArgumentGroup(width);
        }

        CnsValue Read(string key, CnsValue fallback) =>
            parameters.TryGetValue(key, out var expression) ? expression(this) : fallback;
    }
}
