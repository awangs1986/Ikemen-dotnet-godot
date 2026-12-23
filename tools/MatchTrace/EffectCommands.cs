using Ikemen.Core;
using System.Text.Json;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;

/// <summary>
/// Optional CPU-only effect submission log. It reads the same immutable frame and SFF
/// selection as GodotExplodPresentation, without constructing a texture or changing play.
/// Order here is the order submitted to Show, not a claimed final pixel/depth order.
/// </summary>
internal sealed class EffectCommands
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Boundary(string Phase, long LogicalFrame, int EngineTick, int GameTime, int RngState,
        int? ContactCount, IReadOnlyList<ProjectileCollisionObservation> Shots);
    private sealed record Entry(long Frame, MatchDefinition Assets, List<Boundary> Boundaries);

    private readonly List<Entry> history = [];

    // The callback runs synchronously at the existing engine boundaries. Do not infer
    // a pre-contact box from the AIR pose selected by FinishTick later that frame.
    internal CombatFrame Step(FightingMatch match, TwoPlayerInputFrame input, MatchDefinition assets)
    {
        var samples = new List<Boundary>(5);
        var frame = match.StepWithCollisionObservation(input, null, MatchRoundClockOrder.Direct, observation =>
        {
            samples.Add(new(observation.Boundary.ToString(), observation.LogicalFrame, observation.EngineTick,
                observation.GameTime, observation.RngState, observation.ContactCount, match.CaptureProjectileCollisions()));
        });
        history.Add(new(frame.Frame, assets, samples));
        return frame;
    }

    internal void Write(string path, IReadOnlyList<CombatFrame> frames)
    {
        if (frames.Count != history.Count)
            throw new InvalidDataException("Missing effect observation for a combat frame.");
        using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(output, new
        {
            schema = 1, phase = "effect-submit",
            frames = frames.Select((frame, index) => Publish(frame, history[index]))
        }, Json);
    }

    private static object Publish(CombatFrame frame, Entry entry)
    {
        if (entry.Frame != frame.Frame || entry.Boundaries.Any(s => s.LogicalFrame != frame.Frame))
            throw new InvalidDataException("Mismatched effect observation for a combat frame.");
        var assets = entry.Assets;
        bool barsHidden = frame.HideHud || frame.HideBars;
        var requests = new List<object>(frame.Projectiles.Count + frame.Explods.Count);
        int projectileIndex = 0;
        foreach (var p in frame.Projectiles)
        {
            // No projectile shader binding is present on this baseline; a parameter
            // expression alone is NOT a shader request.
            Emit(true, p.OwnerSlot, p.Instance, p.Id, p.Action, p.Age, p.Presented, p.FightEffects,
                p.EffectLibrary, p.Position, p.StageScale, p.Scale, p.Facing, 1, p.Layer, p.DrawPriority,
                p.DepthProjection, p.Window, p.PaletteRemap, p.PaletteEffect, p.ShadowColor, 0,
                p.ShadowGround, p.Reflects, new { p.Angle, p.XAngle, p.YAngle, p.XShear, p.Projection, p.FocalLength });
        }
        foreach (var e in frame.Explods.Where(e => e.IsVisible(barsHidden))
                     .OrderBy(e => e.InsertedOnTop ? -e.SpawnTick : e.SpawnTick)
                     .ThenBy(e => e.OwnerSlot).ThenBy(e => e.InsertedOnTop ? -e.Instance : e.Instance))
        {
            Emit(false, e.OwnerSlot, e.Instance, e.Id, e.Action, e.Age, e.Presented, e.FightEffects,
                e.EffectLibrary, e.Position, e.StageScale, e.Scale, e.Facing, e.VerticalFacing, e.Layer, e.DrawPriority,
                e.DepthProjection, e.Window, e.PaletteRemap, e.PaletteEffect, e.ShadowColor, e.ShadowDestinationAlpha,
                e.ShadowGround, e.Reflects, new { e.Angle, e.XAngle, e.YAngle, e.XShear, e.Projection, e.FocalLength },
                e.InScreenSpace ? e.ScreenWidth : null, e.ForeignSpriteSlot, e.Transparency, e.Shader);
        }
        return new
        {
            frame.Frame, frame.Tick, frame.RngState, entry.Boundaries, barsHidden, frame.HideShadows, frame.AllPalette,
            suppressed = frame.Projectiles.Count + frame.Explods.Count - requests.Count, requests
        };

        // Keep rejected submissions with their reason. They do not advance the
        // child index used by accepted projectiles in GodotExplodPresentation.Show.
        void Emit(bool projectile, int slot, long instance, int id, int action, int age, AirFrameSample? sample,
            bool fightEffect, string? library, CombatVector at, float units, CombatVector size, int facing,
            int verticalFacing, int layer, int priority, FighterDepthProjection? depth, FighterSpriteWindow window,
            SpritePaletteMap? remap, FighterPaletteEffect? paletteEffect, int shadowColor, int shadowAlpha,
            float shadowGround, bool reflects, object transform, float? screenWidth = null, int? foreignSlot = null,
            AirDisplay? transparency = null, SpriteShaderFrame? shader = null)
        {
            int childIndex = projectile ? projectileIndex : -1;
            var owner = frame.FindPlayer(slot);
            int spriteSlot = foreignSlot ?? slot;
            int member = (foreignSlot.HasValue ? frame.FindPlayer(spriteSlot) : owner)?.Team?.MemberIndex ?? 0;
            var art = sample?.GetSpriteElement();
            string? rejection = layer is < -1 or > 1 ? "layer" : art is not { IsBlankSprite: false } ? "no-sprite" : null;
            object? selection = null;
            if (rejection is null && art is not null)
            {
                var sprites = fightEffect ? assets.GetFightVisuals(library ?? "f")?.Sprites :
                    spriteSlot > 2 ? assets.GetFighterArt(spriteSlot).Sprites : assets.GetFighterArt(spriteSlot, member).Sprites;
                var sprite = sprites?.Find(unchecked((ushort)art.Group), unchecked((ushort)art.Number));
                if (sprites is null) rejection = "missing-sheet";
                else if (sprite is null) rejection = "missing-sprite";
                else if (sprite.PixelData.IsEmpty) rejection = "empty-sprite";
                else
                {
                    int palette = fightEffect ? 0 : spriteSlot > 2 ? assets.GetFighterSource(spriteSlot).Palette ?? 1
                        : assets.GetFighterSource(spriteSlot, member).Palette ?? 1;
                    selection = new
                    {
                        sprite.Group, sprite.Number, sprite.AxisX, sprite.AxisY, sprite.Width, sprite.Height,
                        maskIndexZero = !sprite.IsTrueColor, palette, resolvedPalette = sprites.PaletteFor(sprite, palette, remap)
                    };
                    if (projectile) projectileIndex++;
                }
            }

            var pose = sample?.GetVisualPose();
            var display = transparency ?? pose?.Display;
            int z = 1032 + 520 * Math.Clamp(layer, -1, 1) + Math.Clamp(priority, -255, 255); // GodotFightDrawOrder.Sprite
            requests.Add(new
            {
                order = requests.Count, projectile, slot, instance, id, age, action, rejection, childIndex,
                layer, priority, z, at, units, size, facing, verticalFacing, screenWidth, depth, window, transform,
                element = sample?.ElementIndex, elementTime = sample?.ElementTime,
                group = art?.Group, number = art?.Number, flipX = art?.FlipX, flipY = art?.FlipY,
                offset = pose is { } value ? new { value.Offset.X, value.Offset.Y } : null,
                display = display is { } d ? new
                {
                    scale = new { d.Scale.X, d.Scale.Y }, d.Angle, d.Blend, d.SourceAlpha, d.DestinationAlpha
                } : null,
                fightEffect, library, spriteSlot, member, selection, remap = remap?.Indices, paletteEffect,
                brightness = owner?.IgnoreSuperPauseDarkening == true ? 1 : frame.SuperPauseBrightness ?? 1,
                shadowColor, shadowAlpha, shadowGround, reflects, shader
            });
        }
    }
}
