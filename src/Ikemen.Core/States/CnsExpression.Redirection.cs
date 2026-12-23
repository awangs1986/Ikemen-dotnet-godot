// Ikemen GO v1.0.0 compiler.go expValue and bytecode.go OC_p2. See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private Operand ReadP2() => ReadRedirectedOperand("P2", context => context.Subject.ActiveOpponent);

    // Read the owner of the selected fighter's current state, including in negative states.
    private Operand ReadStateOwner() => ReadRedirectedOperand("StateOwner", context => context.Subject.StateOwner.RootCharacter);

    private Operand ReadNumHelpers()
    {
        if (!Take("(")) return Runtime(fighter => fighter.CountHelpers(new(0)));
        var id = Expression(1);
        if (!Take(")")) throw Error("Expected closing NumHelper parenthesis");
        return Contextual(context => context.Subject.CountHelpers(id(context.AtOrigin)));
    }

    private Operand ReadIndexedRedirection(bool helper)
    {
        string name = helper ? "Helper" : "Target";
        Operand id = _ => new(-1), index = _ => new(0);
        if (Take("("))
        {
            id = Expression(1);
            if (Take(",")) index = Expression(1);
            if (!Take(")")) throw Error($"Expected closing {name} parenthesis");
        }
        return ReadRedirectedOperand(name, context =>
        {
            // Bytecode evaluates both arguments once at the origin, then looks up
            // the actor relative to the current subject, even in nested redirects.
            var caller = context.AtOrigin;
            int wanted = id(caller).Integer;
            int slot = index(caller).Integer;
            var subject = context.Subject;
            var actor = helper ? subject.FindHelper(wanted, slot) : subject.TargetForExpression(wanted, slot);
            if (actor is not null) return actor;
            if (slot < 0)
                subject.AppendScriptWarning(helper ? "helper redirection index cannot be negative"
                    : "target redirection index cannot be negative");
            else
                subject.AppendScriptWarning(helper
                    ? FormattableString.Invariant($"has no helper with ID {wanted} and index {slot}")
                    : FormattableString.Invariant($"has no target with hit ID {wanted} and index {slot}"));
            return null;
        });
    }

    private Operand ReadHelperVariable()
    {
        if (!Take("(")) throw Error("Expected HelperVar field");
        string field = Identifier();
        if (!Take(")")) throw Error("Expected closing HelperVar parenthesis");
        Func<FighterStateMachine, CnsValue> read = field switch
        {
            "helpertype" => f => new((int)f.SpawnType),
            "clsnproxy" => f => CnsValue.Bool(f.IsCollisionProxy),
            "ownclsnscale" => f => CnsValue.Bool(f.OwnCollisionScale),
            "id" => f => new(f.HelperId),
            "keyctrl" => f => CnsValue.Bool(f.HasHelperInputControl),
            "ownpal" => f => CnsValue.Bool(f.OwnsPalette),
            "ownprojectile" => f => CnsValue.Bool(f.OwnsProjectile),
            "preserve" => f => CnsValue.Bool(f.PreserveHelper),
            _ => throw Error($"Unsupported HelperVar field '{field}'")
        };
        return Runtime(f => f.IsHelper ? read(f) : new(double.NaN));
    }

    private Operand ReadRedirectedOperand(string name, Func<Evaluation, FighterStateMachine?> select)
    {
        if (!Take(",")) throw Error($"Expected ',' after {name}");
        var operand = Atom(redirected: true);
        return Contextual(context => select(context) is { } subject
            ? operand(context with { Subject = subject }) : new(double.NaN));
    }

    private Operand ReadTargetCount()
    {
        if (!Take("(")) return Runtime(fighter => fighter.CountTargets(new(-1)));
        var id = Expression(1);
        if (!Take(")")) throw Error("Expected closing NumTarget parenthesis");
        return Contextual(context => context.Subject.CountTargets(id(context.AtOrigin)));
    }

    private Operand ReadTextCount()
    {
        if (!Take("(")) return Runtime(fighter => fighter.CountFightText(new(-1)));
        var id = Expression(1);
        if (!Take(")")) throw Error("Expected closing NumText parenthesis");
        return Contextual(context => context.Subject.CountFightText(id(context.AtOrigin)));
    }

    private Operand ReadProjectileContactTime(ProjectileContactKind? kind)
    {
        if (!Take("(")) throw Error("Expected projectile ID argument");
        var id = Expression(1);
        if (!Take(")")) throw Error("Expected closing projectile contact timer parenthesis");
        return Contextual(context =>
        {
            var requested = id(context.AtOrigin);
            return double.IsNaN(requested.Value) ? requested :
                new(context.Subject.ReadProjectileContactTime(requested.Integer, kind));
        });
    }

    private Operand ReadProjectileVariable()
    {
        if (!Take("(")) throw Error("Expected ProjVar argument list");
        var id = Expression(1);
        if (!Take(",")) throw Error("Expected ProjVar index");
        var index = Expression(1);
        if (!Take(",")) throw Error("Expected ProjVar field");
        string field = Identifier();
        string axis = "";
        bool closed = false;
        if (field == "angle")
        {
            closed = Take(")");
            if (!closed)
            {
                axis = Identifier();
                if (axis is not ("x" or "y")) throw Error($"Unsupported ProjVar angle axis '{axis}'");
            }
        }
        else if (field == "shadow")
        {
            axis = Identifier();
            if (axis is not ("r" or "g" or "b")) throw Error($"Unsupported ProjVar shadow channel '{axis}'");
        }
        else if (field is "pos" or "vel" or "accel" or "remvelocity" or "velmul" or "scale")
        {
            axis = Identifier();
            if (axis is not ("x" or "y" or "z") || field == "scale" && axis == "z")
                throw Error($"Unsupported ProjVar axis '{axis}' for '{field}'");
        }
        else if (field is not ("anim" or "animelem" or "attr" or "drawpal.group" or "drawpal.index" or "guardflag" or "hitflag" or "facing" or "highbound" or "lowbound"
            or "pausemovetime" or "projcancelanim" or "projedgebound" or "projhitanim" or "projhits"
            or "projhitsmax" or "projid" or "projlayerno" or "projmisstime" or "projpriority" or "projremanim" or "projremove"
            or "projremovetime" or "projsprpriority" or "projstagebound" or "xshear" or "supermovetime" or "teamside" or "time"))
            throw Error($"Unsupported ProjVar field '{field}'");
        if (!closed && !Take(")")) throw Error("Expected closing ProjVar parenthesis");

        int filter = 0;
        if (field is "attr" or "guardflag" or "hitflag")
        {
            bool complement = Take("!=");
            if (!complement && !Take("=")) throw Error($"Expected ProjVar {field} comparison");
            filter = field == "attr" ? ReadHitAttributeMask() : ReadHitFlagMask("ProjVar");
            if (complement) filter = ~filter; // GO tests overlap against this mask, not the negation of overlap.
        }

        return Contextual(context =>
        {
            var caller = context.AtOrigin;
            return context.Subject.ReadProjectileVariable(id(caller).Integer, index(caller).Integer,
                field, axis, filter, context.Origin);
        });
    }

    private int ReadHitFlagMask(string trigger)
    {
        string flags = Identifier();
        HitFlags mask = 0;
        foreach (char flag in flags)
            mask |= flag switch
            {
                'h' => HitFlags.High, 'l' => HitFlags.Low, 'm' => HitFlags.High | HitFlags.Low,
                'a' => HitFlags.Air, 'f' => HitFlags.Falling, 'd' => HitFlags.Down, 'p' => HitFlags.Projectile,
                _ => throw Error($"Invalid {trigger} flag '{flag}'")
            };
        if (index < text.Length && text[index] is '+' or '-')
            mask |= text[index++] == '+' ? HitFlags.Plus : HitFlags.Minus;
        return (int)mask;
    }

    private Operand ReadExplodVariable()
    {
        if (!Take("(")) throw Error("Expected ExplodVar argument list");
        var id = Expression(1);
        if (!Take(",")) throw Error("Expected ExplodVar index");
        var index = Expression(1);
        if (!Take(",")) throw Error("Expected ExplodVar field");
        string field = Identifier();
        string axis = "";
        bool closed = false;
        if (field == "angle")
        {
            closed = Take(")");
            if (!closed)
            {
                axis = Identifier();
                if (axis is not ("x" or "y")) throw Error($"Unsupported ExplodVar angle axis '{axis}'");
            }
        }
        else if (field is "pos" or "vel" or "accel" or "friction" or "scale")
        {
            axis = Identifier();
            if (axis is not ("x" or "y" or "z") || field == "scale" && axis == "z")
                throw Error($"Unsupported ExplodVar axis '{axis}' for '{field}'");
        }
        else if (field is not ("anim" or "animplayerno" or "spriteplayerno" or "animelem" or "animelemtime" or "animtime" or "xshear"
            or "drawpal.group" or "drawpal.index"
            or "time" or "id" or "bindid" or "bindtime" or "facing" or "ignorehitpause" or "layerno"
            or "sprpriority" or "pausemovetime" or "removetime"))
            throw Error($"Unsupported ExplodVar field '{field}'");

        if (!closed && !Take(")")) throw Error("Expected closing ExplodVar parenthesis");
        return Contextual(context =>
        {
            var caller = context.AtOrigin;
            return context.Subject.ReadExplodVariable(id(caller), index(caller), field, axis, context.Origin);
        });
    }

    private Operand ReadCollisionOverlap()
    {
        if (!Take("(")) throw Error("Expected ClsnOverlap argument list");
        var first = ReadBoxKind("ClsnOverlap");
        if (!Take(",")) throw Error("Expected ClsnOverlap target ID");
        var id = Expression(1);
        if (!Take(",")) throw Error("Expected ClsnOverlap target box");
        var second = ReadBoxKind("ClsnOverlap");
        if (!Take(")")) throw Error("Expected closing ClsnOverlap parenthesis");
        return Contextual(c => CnsValue.Bool(c.Subject.ReadCollisionOverlap(first, id(c.AtOrigin).Integer, second, c.Origin)));
    }

    private Operand ReadProjectileCollisionOverlap()
    {
        if (!Take("(")) throw Error("Expected ProjClsnOverlap argument list");
        var index = Expression(1);
        if (!Take(",")) throw Error("Expected ProjClsnOverlap target ID");
        var id = Expression(1);
        if (!Take(",")) throw Error("Expected ProjClsnOverlap target box");
        var group = ReadBoxKind("ProjClsnOverlap");
        if (!Take(")")) throw Error("Expected closing ProjClsnOverlap parenthesis");
        return Contextual(c => CnsValue.Bool(c.Subject.ReadProjectileOverlap(index(c.AtOrigin).Integer,
            id(c.AtOrigin).Integer, group, c.Origin)));
    }

    private CollisionBoxKind ReadBoxKind(string trigger)
    {
        string name = Identifier();
        return CollisionBoxGroups.Parse(name) is { } kind && kind != CollisionBoxKind.None
            ? kind : throw Error($"Unsupported {trigger} box '{name}'");
    }

    private Operand ReadCollisionVariable()
    {
        if (!Take("(")) throw Error("Expected ClsnVar argument list");
        var group = ReadBoxKind("ClsnVar");
        if (!Take(",")) throw Error("Expected ClsnVar index");
        var index = Expression(1);
        if (!Take(",")) throw Error("Expected ClsnVar edge");
        string edge = Identifier();
        if (edge is not ("back" or "top" or "front" or "bottom")) throw Error($"Invalid ClsnVar edge '{edge}'");
        if (!Take(")")) throw Error("Expected closing ClsnVar parenthesis");
        return Contextual(c =>
        {
            int slot = index(c.AtOrigin).Integer;
            if (c.Subject.ScriptBoxes(group, c.Origin) is not { } sample || slot < 0 || slot >= sample.Boxes.Count)
                return new(double.NaN);
            var box = sample.Boxes[slot];
            float value = edge switch { "back" => box.Left, "top" => box.Top, "front" => box.Right, _ => box.Bottom };
            return CnsValue.Float(value * c.LocalScaleRatio);
        });
    }

    private Operand ReadAnimationElementVariable()
    {
        if (!Take("(")) throw Error("Expected AnimElemVar field");
        string field = Identifier();
        if (!Take(")")) throw Error("Expected closing AnimElemVar parenthesis");
        Func<AirElement, CnsValue> read = field switch
        {
            "alphadest" => e => new(e.Display.DestinationAlpha), "alphasource" => e => new(e.Display.SourceAlpha),
            "angle" => e => CnsValue.Float(e.Display.Angle),
            "group" => e => new(e.Group), "image" => e => new(e.Number), "time" => e => new(e.Duration),
            "hflip" => e => CnsValue.Bool(e.FlipX), "vflip" => e => CnsValue.Bool(e.FlipY),
            "xoffset" => e => new(e.OffsetX), "yoffset" => e => new(e.OffsetY),
            "xscale" => e => CnsValue.Float(e.Display.Scale.X), "yscale" => e => CnsValue.Float(e.Display.Scale.Y),
            "numclsn1" => e => new(e.AttackBoxes.Count), "numclsn2" => e => new(e.HurtBoxes.Count),
            _ => throw Error($"Invalid AnimElemVar field '{field}'")
        };
        return Runtime(f => f.Animation?.State.Element is { } element ? read(element) : new(double.NaN));
    }

    private Operand ReadSpriteVariable()
    {
        if (!Take("(")) throw Error("Expected SpriteVar field");
        string field = Identifier();
        if (!Take(")")) throw Error("Expected closing SpriteVar parenthesis");
        Func<IndexedSprite, float, CnsValue> read = field switch
        {
            "group" => (sprite, _) => new(sprite.Group),
            "image" => (sprite, _) => new(sprite.Number),
            "width" => (sprite, ratio) => CnsValue.Float(sprite.Width * ratio),
            "height" => (sprite, ratio) => CnsValue.Float(sprite.Height * ratio),
            "xoffset" => (sprite, ratio) => CnsValue.Float(sprite.AxisX * ratio),
            "yoffset" => (sprite, ratio) => CnsValue.Float(sprite.AxisY * ratio),
            _ => throw Error($"Invalid SpriteVar field '{field}'")
        };
        return Contextual(c => c.Subject.ReadCurrentSprite() is { } sprite
            ? read(sprite, c.LocalScaleRatio) : new(double.NaN));
    }

    private Operand ReadSpatialOperand(string name, string axis) => Contextual((name, axis) switch
    {
        ("pos", "x") => c => CnsValue.Float(c.Subject.MatchPosition.X * c.LocalScaleRatio - c.Origin.CameraCenterX),
        ("pos", "y") => c => CnsValue.Float((c.Subject.MatchPosition.Y - c.Subject.GroundOffset) * c.LocalScaleRatio),
        ("pos", "z") => c => CnsValue.Float(c.Subject.MatchPosition.Z * c.LocalScaleRatio),
        ("vel", "x") => c => CnsValue.Float(c.Subject.VelocityX * c.LocalScaleRatio),
        ("vel", "y") => c => CnsValue.Float(c.Subject.VelocityY * c.LocalScaleRatio),
        ("vel", "z") => c => CnsValue.Float(c.Subject.VelocityZ * c.LocalScaleRatio),
        ("screenpos", "x") => c => ReadScreenPosition(c, horizontal: true),
        ("screenpos", "y") => c => ReadScreenPosition(c, horizontal: false),
        ("camerapos", "x") => c => CnsValue.Float(c.Origin.CameraCenterX),
        ("camerapos", "y") => c => CnsValue.Float((c.Origin.ScriptCamera?.Vertical.ScriptPosition ?? 0) / c.Origin.LocalScale),
        _ => throw Error($"Unsupported CNS trigger '{name} {axis}'"),
    });

    private static CnsValue ReadScreenPosition(Evaluation c, bool horizontal)
    {
        float subjectScale = c.Subject.LocalScale;
        float originScale = c.Origin.LocalScale;
        if (c.Origin.ScriptCamera is not { } camera ||
            !(subjectScale > 0 && float.IsFinite(subjectScale) && originScale > 0 && float.IsFinite(originScale)))
            return CnsValue.Float(horizontal
                ? c.Subject.MatchPosition.X * c.LocalScaleRatio - c.Origin.ScreenCameraLeftX
                : c.Subject.ScreenPositionY * c.LocalScaleRatio);

        // char.go screenPosX/Y first subtract the physical screen origin.
        // Only then do OC_screenpos_x/y convert to the caller's local units.
        // Moving that division before subtraction loses precision on wide stages.
        float position = horizontal ? c.Subject.MatchPosition.X : c.Subject.MatchPosition.Y;
        float screen = horizontal ? camera.ScreenLeft - camera.OffsetX : camera.Vertical.ScreenPosition - camera.OffsetY;
        float world = position * subjectScale;
        return CnsValue.Float((world - screen) / originScale);
    }

    private Operand? ReadFighterSizeConstant(string key)
    {
        switch (key)
        {
            case "size.xscale": return Runtime(f => CnsValue.Float(f.AuthoredSize.ScaleX));
            case "size.yscale": return Runtime(f => CnsValue.Float(f.AuthoredSize.ScaleY));
            case "size.proj.doscale": return Runtime(f => new(f.AuthoredSize.ProjectileScaleFlag));
            case "size.weight": return Runtime(f => new(f.AuthoredSize.Weight));
            case "size.pushfactor": return Runtime(f => CnsValue.Float(f.AuthoredSize.PushFactor));
        }
        // The legacy spelling aliases the front width. These constants read the character's
        // authored [Size] values even while HitDef has changed the current guard distance.
        Func<FighterSize, float>? read = key switch
        {
            "size.ground.back" => size => -size.Stand.Left,
            "size.ground.front" => size => size.Stand.Right,
            "size.air.back" => size => -size.Air.Left,
            "size.air.front" => size => size.Air.Right,
            "size.shadowoffset" => size => size.ShadowOffset,
            "size.draw.offset.x" => size => size.DrawX,
            "size.draw.offset.y" => size => size.DrawY,
            "size.depth.top" => size => size.BodyDepth.Top,
            "size.depth.bottom" => size => size.BodyDepth.Bottom,
            "size.height" => size => -size.Stand.Top,
            "size.head.pos.x" => size => size.HeadPosition.X,
            "size.head.pos.y" => size => size.HeadPosition.Y,
            "size.mid.pos.x" => size => size.MidPosition.X,
            "size.mid.pos.y" => size => size.MidPosition.Y,
            "size.attack.dist" or "size.attack.dist.width.front" => size => size.GuardFront.X,
            "size.attack.dist.width.back" => size => size.GuardBack.X,
            "size.attack.dist.height.top" => size => size.GuardFront.Y,
            "size.attack.dist.height.bottom" => size => size.GuardBack.Y,
            "size.attack.dist.depth.top" => size => size.GuardFront.Z,
            "size.attack.dist.depth.bottom" => size => size.GuardBack.Z,
            "size.proj.attack.dist" or "size.proj.attack.dist.width.front" => size => size.ProjectileGuardDistance.Front.X,
            "size.proj.attack.dist.width.back" => size => size.ProjectileGuardDistance.Back.X,
            "size.proj.attack.dist.height.top" => size => size.ProjectileGuardDistance.Front.Y,
            "size.proj.attack.dist.height.bottom" => size => size.ProjectileGuardDistance.Back.Y,
            "size.proj.attack.dist.depth.top" => size => size.ProjectileGuardDistance.Front.Z,
            "size.proj.attack.dist.depth.bottom" => size => size.ProjectileGuardDistance.Back.Z,
            "size.attack.depth.top" => size => size.AttackDepth.Top,
            "size.attack.depth.bottom" => size => size.AttackDepth.Bottom,
            _ => null,
        };
        return read is null ? null : Contextual(c =>
            CnsValue.Float(read(c.Subject.AuthoredSize) * (c.Subject.HomeLocalScale / c.Origin.LocalScale)));
    }

    private Operand ReadScaledGetHitVar(string field) => Contextual(field switch
    {
        "xoff" => c => CnsValue.Float(c.Subject.HitPositionOffset.X * c.LocalScaleRatio),
        "yoff" => c => CnsValue.Float(c.Subject.HitPositionOffset.Y * c.LocalScaleRatio),
        "zoff" => c => CnsValue.Float(c.Subject.HitPositionOffset.Z * c.LocalScaleRatio),
        "xvel" => c => CnsValue.Float(c.Subject.HitVelocity.X * c.LocalScaleRatio),
        "yvel" => c => CnsValue.Float(c.Subject.HitVelocity.Y * c.LocalScaleRatio),
        "zvel" => c => CnsValue.Float(c.Subject.HitVelocity.Z * c.LocalScaleRatio),
        "xaccel" => c => CnsValue.Float(c.Subject.HitAcceleration.X * c.LocalScaleRatio),
        "yaccel" => c => CnsValue.Float(c.Subject.HitAcceleration.Y * c.LocalScaleRatio),
        "zaccel" => c => CnsValue.Float(c.Subject.HitAcceleration.Z * c.LocalScaleRatio),
        "xveladd" => c => CnsValue.Float(c.Subject.KoVelocityDelta.X * c.LocalScaleRatio),
        "yveladd" => c => CnsValue.Float(c.Subject.KoVelocityDelta.Y * c.LocalScaleRatio),
        "ground.velocity.x" => c => CnsValue.Float(c.Subject.GroundHitVelocity.X * c.LocalScaleRatio),
        "ground.velocity.y" => c => CnsValue.Float(c.Subject.GroundHitVelocity.Y * c.LocalScaleRatio),
        "ground.velocity.z" => c => CnsValue.Float(c.Subject.GroundHitVelocity.Z * c.LocalScaleRatio),
        "guard.velocity.x" => c => CnsValue.Float(c.Subject.GuardHitVelocity.X * c.LocalScaleRatio),
        "guard.velocity.y" => c => CnsValue.Float(c.Subject.GuardHitVelocity.Y * c.LocalScaleRatio),
        "guard.velocity.z" => c => CnsValue.Float(c.Subject.GuardHitVelocity.Z * c.LocalScaleRatio),
        "down.velocity.x" => c => CnsValue.Float(c.Subject.DownHitVelocity.X * c.LocalScaleRatio),
        "down.velocity.y" => c => CnsValue.Float(c.Subject.DownHitVelocity.Y * c.LocalScaleRatio),
        "down.velocity.z" => c => CnsValue.Float(c.Subject.DownHitVelocity.Z * c.LocalScaleRatio),
        "airguard.velocity.x" => c => CnsValue.Float(c.Subject.AirGuardHitVelocity.X * c.LocalScaleRatio),
        "airguard.velocity.y" => c => CnsValue.Float(c.Subject.AirGuardHitVelocity.Y * c.LocalScaleRatio),
        "airguard.velocity.z" => c => CnsValue.Float(c.Subject.AirGuardHitVelocity.Z * c.LocalScaleRatio),
        "air.velocity.x" => c => CnsValue.Float(c.Subject.AirHitVelocity.X * c.LocalScaleRatio),
        "air.velocity.y" => c => CnsValue.Float(c.Subject.AirHitVelocity.Y * c.LocalScaleRatio),
        "air.velocity.z" => c => CnsValue.Float(c.Subject.AirHitVelocity.Z * c.LocalScaleRatio),
        "fall.envshake.ampl" => c => new((int)(c.Subject.ReceivedFallShake.Amplitude * c.LocalScaleRatio)),
        "fall.xvel" => c => ReadOptionalFallVelocity(c.Subject.FallVelocity.X, c.LocalScaleRatio),
        "fall.yvel" => c => CnsValue.Float(c.Subject.FallVelocityY * c.LocalScaleRatio),
        "fall.zvel" => c => ReadOptionalFallVelocity(c.Subject.FallVelocity.Z, c.LocalScaleRatio),
        _ => throw Error($"Unsupported GetHitVar field '{field}'"),
    });

    private static CnsValue ReadOptionalFallVelocity(float value, float scale) =>
        CnsValue.Float(float.IsNaN(value) ? -32760 : value * scale);

    private static bool IsScaledRecoveryConstant(string key) => key is
        "movement.air.gethit.groundlevel" or "movement.air.gethit.groundrecover.ground.threshold" or
        "movement.air.gethit.groundrecover.groundlevel" or "movement.air.gethit.airrecover.threshold" or
        "movement.air.gethit.airrecover.yaccel" or "movement.air.gethit.trip.groundlevel" or
        "movement.down.bounce.offset.x" or "movement.down.bounce.offset.y" or
        "movement.down.bounce.yaccel" or "movement.down.bounce.groundlevel" or
        "velocity.air.gethit.groundrecover.x" or "velocity.air.gethit.groundrecover.y" or
        "velocity.air.gethit.airrecover.add.x" or "velocity.air.gethit.airrecover.add.y" or
        "velocity.air.gethit.airrecover.back" or "velocity.air.gethit.airrecover.fwd" or
        "velocity.air.gethit.airrecover.up" or "velocity.air.gethit.airrecover.down";
}
