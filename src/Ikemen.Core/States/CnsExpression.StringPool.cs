// Ikemen GO v1.0.0 compiler.go Const compilation. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    // Other Const names use the same character string pool as text controllers.
    private static readonly HashSet<string> DirectConstantOpcodes = new(StringComparer.Ordinal)
    {
        "data.life", "data.power", "data.dizzypoints",
        "data.guardpoints", "data.attack", "data.defence",
        "data.fall.defence_up", "data.fall.defence_mul", "data.liedown.time",
        "data.airjuggle", "data.sparkno", "data.guard.sparkno",
        "data.hitsound.channel", "data.guardsound.channel", "data.ko.echo",
        "data.volume", "data.intpersistindex", "data.floatpersistindex",
        "size.xscale", "size.yscale", "size.ground.back",
        "size.ground.front", "size.air.back", "size.air.front",
        "size.height", "size.attack.dist", "size.attack.dist.width.front",
        "size.attack.dist.width.back", "size.attack.dist.height.top", "size.attack.dist.height.bottom",
        "size.attack.dist.depth.top", "size.attack.dist.depth.bottom", "size.attack.depth.top",
        "size.attack.depth.bottom", "size.proj.attack.dist", "size.proj.attack.dist.width.front",
        "size.proj.attack.dist.width.back", "size.proj.attack.dist.height.top", "size.proj.attack.dist.height.bottom",
        "size.proj.attack.dist.depth.top", "size.proj.attack.dist.depth.bottom", "size.proj.doscale",
        "size.head.pos.x", "size.head.pos.y", "size.mid.pos.x",
        "size.mid.pos.y", "size.shadowoffset", "size.draw.offset.x",
        "size.draw.offset.y", "size.depth.top", "size.depth.bottom",
        "size.weight", "size.pushfactor", "velocity.air.gethit.airrecover.add.x",
        "velocity.air.gethit.airrecover.add.y", "velocity.air.gethit.airrecover.back", "velocity.air.gethit.airrecover.down",
        "velocity.air.gethit.airrecover.fwd", "velocity.air.gethit.airrecover.mul.x", "velocity.air.gethit.airrecover.mul.y",
        "velocity.air.gethit.airrecover.up", "velocity.air.gethit.groundrecover.x", "velocity.air.gethit.groundrecover.y",
        "velocity.air.gethit.ko.add.x", "velocity.air.gethit.ko.add.y", "velocity.air.gethit.ko.ymin",
        "velocity.airjump.back.x", "velocity.airjump.down.x", "velocity.airjump.down.y",
        "velocity.airjump.down.z", "velocity.airjump.fwd.x", "velocity.airjump.neu.x",
        "velocity.airjump.up.x", "velocity.airjump.up.y", "velocity.airjump.up.z",
        "velocity.airjump.y", "velocity.ground.gethit.ko.add.x", "velocity.ground.gethit.ko.add.y",
        "velocity.ground.gethit.ko.xmul", "velocity.ground.gethit.ko.ymin", "velocity.jump.back.x",
        "velocity.jump.down.x", "velocity.jump.down.y", "velocity.jump.down.z",
        "velocity.jump.fwd.x", "velocity.jump.neu.x", "velocity.jump.up.x",
        "velocity.jump.up.y", "velocity.jump.up.z", "velocity.jump.y",
        "velocity.run.back.x", "velocity.run.back.y", "velocity.run.down.x",
        "velocity.run.down.y", "velocity.run.down.z", "velocity.run.fwd.x",
        "velocity.run.fwd.y", "velocity.run.up.x", "velocity.run.up.y",
        "velocity.run.up.z", "velocity.runjump.back.x", "velocity.runjump.back.y",
        "velocity.runjump.down.x", "velocity.runjump.down.y", "velocity.runjump.down.z",
        "velocity.runjump.fwd.x", "velocity.runjump.up.x", "velocity.runjump.up.y",
        "velocity.runjump.up.z", "velocity.runjump.y", "velocity.walk.back.x",
        "velocity.walk.down.x", "velocity.walk.down.y", "velocity.walk.down.z",
        "velocity.walk.fwd.x", "velocity.walk.up.x", "velocity.walk.up.y",
        "velocity.walk.up.z", "movement.airjump.num", "movement.airjump.height",
        "movement.yaccel", "movement.stand.friction", "movement.crouch.friction",
        "movement.stand.friction.threshold", "movement.crouch.friction.threshold", "movement.air.gethit.groundlevel",
        "movement.air.gethit.groundrecover.ground.threshold", "movement.air.gethit.groundrecover.groundlevel", "movement.air.gethit.airrecover.threshold",
        "movement.air.gethit.airrecover.yaccel", "movement.air.gethit.trip.groundlevel", "movement.down.bounce.offset.x",
        "movement.down.bounce.offset.y", "movement.down.bounce.yaccel", "movement.down.bounce.groundlevel",
        "movement.down.gethit.offset.x", "movement.down.gethit.offset.y", "movement.down.friction.threshold",
    };
}
