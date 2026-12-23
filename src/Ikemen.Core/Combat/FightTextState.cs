// Ikemen GO v1.0.0 font.go TextSprite.updateVel and TextSprite.Update.
using System;
using System.Numerics;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

internal readonly record struct FightTextState(FightTextFrame Frame)
{
    // Values are stored in the original frame's coordinate space. Changing localcoord only
    // affects subsequent authored edits. Values already applied retain their screen size.
    internal int EditWidth { get; init; } = Frame.LocalCoordinateWidth;
    internal float? FontScale { get; init; }
    internal CharacterPalFxDefinition Palette { get; init; } =
        new(0, 1, 0, default, new(256, 256, 256), default, default, default, default, false);
    internal long PaletteTick { get; init; }
    internal string? Template { get; init; }
    internal CnsValue[] Arguments { get; init; } = [];
    internal int Remaining { get; init; } = 1;
    internal int ElapsedTicks { get; init; }
    internal float TextDelay { get; init; }
    internal Vector2 Displacement { get; init; }
    internal Vector2 Velocity { get; init; }
    internal Vector2 MaxDistance { get; init; }
    internal Vector2 Friction { get; init; } = Vector2.One;
    internal Vector2 Acceleration { get; init; }
    internal float ScreenWidth { get; init; } = 320;

    internal FightTextState Advance()
    {
        float stopThreshold = .1f * Frame.LocalCoordinateWidth / ScreenWidth;
        var (x, vx) = AdvanceAxis(Displacement.X, Velocity.X, MaxDistance.X, Friction.X, Acceleration.X, stopThreshold);
        var (y, vy) = AdvanceAxis(Displacement.Y, Velocity.Y, MaxDistance.Y, Friction.Y, Acceleration.Y, stopThreshold);
        return this with
        {
            Remaining = Remaining > 0 ? Remaining - 1 : Remaining, ElapsedTicks = ElapsedTicks + 1,
            Displacement = new(x, y), Velocity = new(vx, vy),
            Frame = Frame with { PaletteEffect = Palette.Time != 0 ? Palette.Sample(PaletteTick) : null },
            Palette = Palette.Time > 0 ? Palette with { Time = Palette.Time - 1 } : Palette,
            PaletteTick = PaletteTick + (Palette.Time != 0 ? 1 : 0),
        };
    }

    internal FightTextFrame Capture()
    {
        if (Displacement == Vector2.Zero && !(TextDelay > 0)) return Frame;
        return Frame with
        {
            X = Frame.X + Displacement.X, Y = Frame.Y + Displacement.Y,
            VisibleCharacters = TextDelay > 0
                ? (int)Math.Clamp((ElapsedTicks + (double)TextDelay) / TextDelay, 0, int.MaxValue) : null,
        };
    }

    private static (float Distance, float Velocity) AdvanceAxis(float distance, float velocity, float limit,
        float friction, float acceleration, float stopThreshold)
    {
        distance += velocity;
        if (limit > 0 && distance >= limit || limit < 0 && distance <= limit)
        {
            distance = limit;
            velocity = 0;
        }
        if (limit != 0 && MathF.Abs(distance) >= MathF.Abs(limit)) return (distance, 0);
        velocity = velocity * friction + acceleration;
        if (MathF.Abs(velocity) < stopThreshold && MathF.Abs(friction) < 1) velocity = 0;
        return (distance, velocity);
    }
}
