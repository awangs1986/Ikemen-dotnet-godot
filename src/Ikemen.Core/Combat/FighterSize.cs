// Ikemen GO v1.0.0 char.go CharSize.init, Char.initConstants, Char.load and sizeToBox.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Numerics;
using Ikemen.Core.Animation;
using Ikemen.Core.Content;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

/// <summary>Extents above and below an entity's position on the stage's depth axis.</summary>
internal readonly record struct CombatDepth(float Top, float Bottom)
{
    internal CombatDepth Scale(float scale) => new(Top * scale, Bottom * scale);

    internal bool Touch(float z, float scale, CombatDepth other, float otherZ, float otherScale) =>
        !((z + Bottom) * scale < (otherZ - other.Top) * otherScale ||
          (z - Top) * scale > (otherZ + other.Bottom) * otherScale);
}

internal sealed record FighterSize(AirBox Stand, AirBox Crouch, AirBox Air, AirBox Down,
    float ScaleX, float ScaleY, float DrawX, float DrawY, int Weight, float PushFactor)
{
    internal int ProjectileScaleFlag { get; init; }
    internal float ShadowOffset { get; init; }
    internal (float X, float Y) HeadPosition { get; init; }
    internal (float X, float Y) MidPosition { get; init; }
    internal CombatVector GuardFront { get; init; }
    internal CombatVector GuardBack { get; init; }
    internal HitGuardDistance ProjectileGuardDistance { get; init; }
    internal CombatDepth BodyDepth { get; init; }
    internal CombatDepth AttackDepth { get; init; }

    public static FighterSize Read(CharacterSection? size, int localWidth)
    {
        float ratio = localWidth / 320f;
        float Value(string key, float fallback)
            => size?.Get(key)?.Text is { Length: > 0 } text ? FighterStateProgram.ReadFloat(text) : fallback;
        AirBox Box(string key, AirBox fallback)
        {
            var values = new[] { fallback.Left, fallback.Top, fallback.Right, fallback.Bottom };
            ReadComponents(size?.Get(key)?.Text, values);
            return new(values[0], values[1], values[2], values[3]);
        }
        var stand = new AirBox(-Value("ground.back", 16 * ratio), -Value("height", 60 * ratio),
                                Value("ground.front", 16 * ratio), 0);
        var air = stand with { Left = -Value("air.back", 12 * ratio), Right = Value("air.front", 12 * ratio) };
        var offset = new float[2];
        ReadComponents(size?.Get("draw.offset")?.Text, offset);
        float[] Range(string key, float front, float back)
        {
            float[] bounds = [front, back];
            ReadComponents(size?.Get(key)?.Text, bounds);
            return bounds;
        }
        var width = Range("attack.dist.width", Value("attack.dist", 160 * ratio), 0);
        var height = Range("attack.dist.height", 1000 * ratio, 1000 * ratio);
        var depth = Range("attack.dist.depth", 4 * ratio, 4 * ratio);
        var projectileWidth = Range("proj.attack.dist.width", Value("proj.attack.dist", 90 * ratio), 0);
        var projectileHeight = Range("proj.attack.dist.height", 1000 * ratio, 1000 * ratio);
        var projectileDepth = Range("proj.attack.dist.depth", 10 * ratio, 10 * ratio);
        var bodyDepth = ReadDepth("depth", 3 * ratio);
        var attackDepth = ReadDepth("attack.depth", 4 * ratio);

        CombatDepth ReadDepth(string key, float fallback)
        {
            float[] bounds = [fallback, fallback];
            ReadComponents(size?.Get(key)?.Text, bounds);
            return new(bounds[0], bounds[1]);
        }
        (float X, float Y) ReadAnchor(string key, float defaultY)
        {
            float[] position = [-5 * ratio, defaultY * ratio];
            ReadComponents(size?.Get(key)?.Text, position);
            return (position[0], position[1]);
        }
        int weight = size?.Get("weight") is { } field ? CharacterIni.ReadInteger(field.Text) : 100;
        return new(Box("stand.sizebox", stand), Box("crouch.sizebox", stand), Box("air.sizebox", air),
            Box("down.sizebox", stand), Value("xscale", 1), Value("yscale", 1),
            offset[0], offset[1], weight, Value("pushfactor", 1))
        {
            ProjectileScaleFlag = size?.Get("proj.doscale") is { } flag ? CharacterIni.ReadInteger(flag.Text) : 0,
            ShadowOffset = Value("shadowoffset", 0),
            HeadPosition = ReadAnchor("head.pos", -90),
            MidPosition = ReadAnchor("mid.pos", -60),
            GuardFront = new(width[0], height[0], depth[0]), GuardBack = new(width[1], height[1], depth[1]),
            ProjectileGuardDistance = new(
                new(projectileWidth[0], projectileHeight[0], projectileDepth[0]),
                new(projectileWidth[1], projectileHeight[1], projectileDepth[1])),
            BodyDepth = bodyDepth, AttackDepth = attackDepth
        };
    }

    private static void ReadComponents(string? text, float[] values)
    {
        if (text is null) return;
        string[] parts = text.Split(',');
        for (int i = 0; i < Math.Min(parts.Length, values.Length); i++)
            if (parts[i].Trim().Length != 0) values[i] = FighterStateProgram.ReadFloat(parts[i]);
    }

    internal AirBox AuthoredBox(char posture) => posture switch { 'C' => Crouch, 'A' => Air, 'L' => Down, _ => Stand };

    public AirBox At(char stateType)
    {
        var box = AuthoredBox(stateType);
        return new(Math.Min(box.Left, box.Right), Math.Min(box.Top, box.Bottom),
                   Math.Max(box.Left, box.Right), Math.Max(box.Top, box.Bottom));
    }
}

/// <summary>A collision transform about an actor's origin in Ikemen gameplay coordinates.</summary>
public readonly record struct CombatBoxTransform(float X, float Y, float ScaleX, float ScaleY, int Facing)
{
    public float AngleDegrees { get; init; }

    /// <summary>Gets the axis-aligned world bounds of a box for presentation and traces.</summary>
    public AirBox ToWorld(AirBox box)
    {
        var scaled = ScaleBox(box);
        if (AngleDegrees == 0)
            return new(scaled.Left + X, scaled.Top + Y, scaled.Right + X, scaled.Bottom + Y);

        Span<Vector2> corners = stackalloc Vector2[4];
        WriteCorners(scaled, corners);
        Vector2 min = corners[0], max = corners[0];
        foreach (var corner in corners[1..])
        {
            min = Vector2.Min(min, corner);
            max = Vector2.Max(max, corner);
        }
        return new(min.X, min.Y, max.X, max.Y);
    }

    internal bool Touch(AirBox box, CombatBoxTransform other, AirBox otherBox)
    {
        if (AngleDegrees == 0 && other.AngleDegrees == 0)
            return Touch(ToWorld(box), other.ToWorld(otherBox));

        Span<Vector2> first = stackalloc Vector2[4];
        Span<Vector2> second = stackalloc Vector2[4];
        WriteCorners(ScaleBox(box), first);
        other.WriteCorners(other.ScaleBox(otherBox), second);
        // The separating axes of both rectangles are needed. A shared edge counts.
        return !Separated(first, second) && !Separated(second, first);
    }

    private AirBox ScaleBox(AirBox box)
    {
        int direction = ScaleX < 0 ? -Facing : Facing;
        float scale = Math.Abs(ScaleX);
        float left = direction < 0 ? -box.Right : box.Left;
        float right = direction < 0 ? -box.Left : box.Right;
        return new(left * scale, box.Top * ScaleY, right * scale, box.Bottom * ScaleY);
    }

    // Ikemen GO v1.0.0 uses the actor's original facing for the angle, even with a negative X scale.
    private void WriteCorners(AirBox box, Span<Vector2> corners)
    {
        float left = box.Left + X, top = box.Top + Y;
        float right = left + (box.Right - box.Left), bottom = top + (box.Bottom - box.Top);
        float radians = -(AngleDegrees * Facing * MathF.PI / 180f);
        float cosine = (float)Math.Cos(radians), sine = (float)Math.Sin(radians);
        corners[0] = Rotate(left, top, cosine, sine);
        corners[1] = Rotate(right, top, cosine, sine);
        corners[2] = Rotate(right, bottom, cosine, sine);
        corners[3] = Rotate(left, bottom, cosine, sine);
    }

    private Vector2 Rotate(float x, float y, float cosine, float sine)
    {
        x -= X;
        y -= Y;
        return new(cosine * x - sine * y + X, sine * x + cosine * y + Y);
    }

    private static bool Separated(ReadOnlySpan<Vector2> first, ReadOnlySpan<Vector2> second)
    {
        for (int i = 0; i < first.Length; i++)
        {
            var start = first[i];
            var end = first[(i + 1) % first.Length];
            var axis = new Vector2(end.Y - start.Y, start.X - end.X);
            var (firstMin, firstMax) = Project(first, axis);
            var (secondMin, secondMax) = Project(second, axis);
            if (firstMax < secondMin || secondMax < firstMin) return true;
        }
        return false;
    }

    private static (float Min, float Max) Project(ReadOnlySpan<Vector2> corners, Vector2 axis)
    {
        float min = float.MaxValue, max = -float.MaxValue;
        foreach (var point in corners)
        {
            float projection = axis.X * point.X + axis.Y * point.Y;
            if (projection < min) min = projection;
            if (projection > max) max = projection;
        }
        return (min, max);
    }

    // System.clsnOverlap, angle1 == angle2 == 0. A shared edge counts.
    public static bool Touch(AirBox a, AirBox b)
        => a.Left <= b.Right && b.Left <= a.Right && a.Top <= b.Bottom && b.Top <= a.Bottom;
}
