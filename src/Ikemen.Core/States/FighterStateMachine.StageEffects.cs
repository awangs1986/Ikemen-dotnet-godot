// Ikemen GO v1.0.0 bytecode.go ModifyShadow and ModifyReflection. See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal FighterStageEffectStyle? ShadowStyle { get; private set; }
    internal FighterStageEffectStyle? ReflectionStyle { get; private set; }

    private void ApplyStageEffectStyle(StateController controller, bool reflection)
    {
        var parameters = controller.Parameters;
        string controllerName = reflection ? "ModifyReflection" : "ModifyShadow";
        if (ResolveControllerTarget(parameters, controllerName) is not { } target) return;
        float ratio = LocalScale / target.LocalScale;
        var previous = reflection ? target.ReflectionStyle : target.ShadowStyle;
        // Evaluate selectors in packet order on the caller, not on the redirected
        // recipient. A later controller can select another element on an earlier cast.
        var artwork = previous?.Artwork;
        int airSlot = parameters.TryGetValue("animplayerno", out var air) ? air(this).Integer : 0;
        int spriteSlot = parameters.TryGetValue("spriteplayerno", out var sprite) ? sprite(this).Integer : 0;
        if (parameters.TryGetValue("anim", out var anim))
            artwork = ResolveCastArt(anim(this).Integer, controller.StageCastLibrary, airSlot, spriteSlot,
                target.effectStageScale, controllerName) ?? artwork;
        if (parameters.TryGetValue("animelem", out var elem))
        {
            int element = elem(this).Integer;
            artwork = artwork?.SelectElement(element);
        }
        int? color = parameters.ContainsKey("color.x")
            ? (Channel("color.x") << 16) | (Channel("color.y") << 8) | Channel("color.z") : previous?.Color;
        int? intensity = parameters.ContainsKey("intensity") ? Channel("intensity") : previous?.Intensity;
        var current = previous?.Transform ?? default;
        // Match the original compiler's field evaluation order.
        bool? keep = parameters.TryGetValue("keeptransform", out var keepTransform)
            ? keepTransform(this).Boolean : current.KeepTransform;
        float offsetX = Coordinate("offset.x", previous?.OffsetX ?? 0);
        float offsetY = Coordinate("offset.y", previous?.OffsetY ?? 0);
        var window = previous?.Window ?? default;
        var bounds = controller.SpriteWindow;
        if (bounds.Length == 4)
            window = new(bounds[0](this).Single * ratio, bounds[1](this).Single * ratio,
                bounds[2](this).Single * ratio, bounds[3](this).Single * ratio);
        else if (bounds.Length > 0)
            target.Warn($"invalid {controllerName} window"); // Short tuples are not evaluated.
        float sx = Number("xscale", current.ScaleX), shear = Number("xshear", current.XShear);
        float sy = Number("yscale", current.ScaleY);
        var angles = new FighterDrawAngles(Number("angle", current.Angles.Z), Number("xangle", current.Angles.X),
            Number("yangle", current.Angles.Y));
        float focal = Number("focallength", current.FocalLength);
        var projection = parameters.TryGetValue("projection", out var mode)
            ? (FighterSpriteProjection)mode(this).Integer : current.Projection;
        var transform = new FighterStageCastTransform(shear, angles, focal, projection, keep, sx, sy);
        var style = new FighterStageEffectStyle(color, intensity)
        {
            Artwork = artwork, Transform = transform, OffsetX = offsetX, OffsetY = offsetY, Window = window,
        };
        if (reflection) target.ReflectionStyle = style == default ? null : style;
        else target.ShadowStyle = style == default ? null : style;

        float Coordinate(string key, float fallback) =>
            parameters.TryGetValue(key, out var value) ? value(this).Single * ratio : fallback;
        float Number(string name, float fallback) =>
            parameters.TryGetValue(name, out var value) ? value(this).Single : fallback;
        int Channel(string name) => parameters.TryGetValue(name, out var value) ? Math.Clamp(value(this).Integer, 0, 255) : 0;
    }

    private FighterCastArt? ResolveCastArt(int number, string library, int airSlot, int spriteSlot,
        float stageScale, string controllerName)
    {
        var airOwner = Owner(airSlot, "animPlayerNo");
        var spriteOwner = Owner(spriteSlot, "spritePlayerNo");
        if (number == -1) return null;
        if (number == -2)
            return new(number, airOwner.PlayerNumber, spriteOwner.PlayerNumber, library, stageScale, 1, null);

        // getShadowReflectionSprite asks the AIR donor to resolve F. A
        // redirect changes who casts, not which character owns the alias.
        library = airOwner.program.ResolveFightEffectPrefix(library);
        bool character = library is "" or "s";
        var effects = character ? null : airOwner.ExplodVisuals(library);
        var action = (character ? airOwner.program.Actions : effects?.Actions)?.Find(number);
        if (action is null) return null;

        // getAnimSprite takes the AIR from the requested table, but the SFF scale
        // is relative to the caller's home coordinate system, even with redirectid.
        if (character && spriteOwner.PlayerNumber != PlayerNumber)
            spriteOwner.SelectBorrowedSpritePalette();
        float scale = character ? spriteOwner.HomeLocalScale / HomeLocalScale : ExplodAnimationScale(effects);
        var cursor = action.CreateCursor();
        cursor.Advance();
        return new(number, airOwner.PlayerNumber, spriteOwner.PlayerNumber, library, stageScale, scale, cursor.Presented)
        {
            Source = action, CharacterArt = character ? spriteOwner.HomeArt : null, EffectArt = effects,
            PaletteSlot = character ? spriteOwner.RequestedPalette : 0,
            PaletteRemap = character ? spriteOwner.spriteArchivePalette ?? spriteOwner.PaletteRemap : null,
        };

        FighterStateMachine Owner(int slot, string parameter)
        {
            var owner = ResolveAnimationSlot(slot);
            if (slot > 0 && slot != owner.PlayerNumber)
                Warn($"Invalid {controllerName} {parameter}: {slot}");
            return owner;
        }
    }
}
