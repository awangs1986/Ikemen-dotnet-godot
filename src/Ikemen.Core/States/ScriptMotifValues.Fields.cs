// Ikemen GO v1.0.0 (81c6da71): src/motif.go tagged fields and resources/defaultMotif.ini.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace Ikemen.Core.States;

internal sealed partial class ScriptMotifValues
{
    // Fixed scalar paths only. A numeric-looking string, byte, int16 layerno, array, map or
    // unrecognized path must not escape into CNS. The defaults below include side inheritance.
    private static FrozenDictionary<string, Field> DefineFields()
    {
        var fields = new Dictionary<string, Field>(StringComparer.OrdinalIgnoreCase);

        void Number(int value, int? blank, params string[] paths)
        {
            foreach (string path in paths)
                fields.Add(path, new(Kind.Integer, new(value), blank));
        }

        void Flag(bool value, params string[] paths)
        {
            foreach (string path in paths)
                fields.Add(path, new(Kind.Boolean, CnsValue.Bool(value)));
        }

        void Text(params string[] prefixes)
        {
            foreach (string prefix in prefixes)
            {
                foreach (string axis in new[] { "xshear", "angle", "xangle", "yangle" })
                    fields.Add(prefix + "." + axis, new(Kind.Float, CnsValue.Float(0)));
                fields.Add(prefix + ".focallength", new(Kind.Float, CnsValue.Float(2048)));
            }
        }

        void Art(int facing, params string[] prefixes)
        {
            Text(prefixes);
            foreach (string prefix in prefixes)
            {
                Number(-1, null, prefix + ".anim");
                Number(facing, 1, prefix + ".facing");
            }
        }

        // Number's second argument is only needed when a blank's Go struct tag
        // differs from the effective default in the embedded screenpack.
        Number(10, null, "title_info.fadein.time", "title_info.fadeout.time", "select_info.fadein.time",
            "select_info.fadeout.time", "select_info.timer.displaytime", "option_info.fadein.time",
            "option_info.fadeout.time", "replay_info.fadein.time", "replay_info.fadeout.time",
            "attract_mode.fadein.time", "attract_mode.fadeout.time", "attract_mode.start.timer.displaytime",
            "hiscore_info.timer.displaytime", "hiscore_info.window.visibleitems");
        Number(-1, null, "title_info.fadein.anim", "title_info.fadeout.anim", "select_info.fadein.anim",
            "select_info.fadeout.anim", "select_info.timer.count", "vs_screen.fadein.anim", "vs_screen.fadeout.anim",
            "vs_screen.timer.count", "demo_mode.fadein.anim", "demo_mode.fadeout.anim",
            "continue_screen.fadein.anim", "continue_screen.fadeout.anim", "victory_screen.fadein.anim",
            "victory_screen.fadeout.anim", "win_screen.fadein.anim", "win_screen.fadeout.anim",
            "option_info.fadein.anim", "option_info.fadeout.anim", "replay_info.fadein.anim",
            "replay_info.fadeout.anim", "attract_mode.fadein.anim", "attract_mode.fadeout.anim",
            "challenger_info.fadein.anim", "challenger_info.fadeout.anim", "hiscore_info.fadein.anim",
            "hiscore_info.fadeout.anim");
        Text("title_info.title", "title_info.menu.item", "title_info.menu.item.active",
            "title_info.menu.item.selected", "title_info.menu.item.selected.active", "title_info.menu.item.value",
            "title_info.menu.item.value.active", "title_info.menu.item.value.conflict", "title_info.menu.item.info",
            "title_info.menu.item.info.active", "title_info.loading", "title_info.footer.title",
            "title_info.footer.info", "title_info.footer.version", "title_info.connecting", "title_info.textinput",
            "infobox.title", "infobox.text", "select_info.stage", "select_info.stage.active",
            "select_info.stage.active2", "select_info.stage.done", "select_info.title", "select_info.record",
            "select_info.timer", "vs_screen.match", "vs_screen.timer", "vs_screen.stage", "continue_screen.continue",
            "continue_screen.yes", "continue_screen.yes.active", "continue_screen.no", "continue_screen.no.active",
            "continue_screen.credits", "victory_screen.winname", "victory_screen.winquote", "win_screen.wintext",
            "option_info.title", "option_info.menu.item", "option_info.menu.item.active",
            "option_info.menu.item.selected", "option_info.menu.item.selected.active", "option_info.menu.item.value",
            "option_info.menu.item.value.active", "option_info.menu.item.value.conflict",
            "option_info.menu.item.info", "option_info.menu.item.info.active", "option_info.textinput",
            "option_info.keymenu.p1.playerno", "option_info.keymenu.p2.playerno", "option_info.keymenu.item",
            "option_info.keymenu.item.active", "option_info.keymenu.item.selected",
            "option_info.keymenu.item.selected.active", "option_info.keymenu.item.value",
            "option_info.keymenu.item.value.active", "option_info.keymenu.item.value.conflict",
            "option_info.keymenu.item.info", "option_info.keymenu.item.info.active", "replay_info.title",
            "replay_info.menu.item", "replay_info.menu.item.active", "replay_info.menu.item.selected",
            "replay_info.menu.item.selected.active", "replay_info.menu.item.value",
            "replay_info.menu.item.value.active", "replay_info.menu.item.value.conflict",
            "replay_info.menu.item.info", "replay_info.menu.item.info.active", "attract_mode.title",
            "attract_mode.menu.item", "attract_mode.menu.item.active", "attract_mode.menu.item.selected",
            "attract_mode.menu.item.selected.active", "attract_mode.menu.item.value",
            "attract_mode.menu.item.value.active", "attract_mode.menu.item.value.conflict",
            "attract_mode.menu.item.info", "attract_mode.menu.item.info.active", "attract_mode.credits",
            "attract_mode.start.insert", "attract_mode.start.press", "attract_mode.start.timer",
            "challenger_info.text", "dialogue_info.p1.name", "dialogue_info.p1.text", "dialogue_info.p2.name",
            "dialogue_info.p2.text", "hiscore_info.title", "hiscore_info.title.rank", "hiscore_info.title.result",
            "hiscore_info.title.name", "hiscore_info.title.face", "hiscore_info.item.rank",
            "hiscore_info.item.rank.active", "hiscore_info.item.rank.active2", "hiscore_info.item.result",
            "hiscore_info.item.result.active", "hiscore_info.item.result.active2", "hiscore_info.item.name",
            "hiscore_info.item.name.active", "hiscore_info.item.name.active2", "hiscore_info.timer",
            "warning_info.title", "warning_info.text");
        Flag(false, "title_info.menu.tween.snap", "title_info.menu.tween.wrap.snap",
            "title_info.menu.item.uppercase", "title_info.menu.item.tween.snap",
            "title_info.menu.item.tween.wrap.snap", "title_info.menu.boxcursor.tween.snap",
            "title_info.menu.boxcursor.tween.wrap.snap", "title_info.menu.boxbg.visible", "select_info.wrapping",
            "select_info.showemptyboxes", "select_info.moveoveremptyboxes", "select_info.searchemptyboxesup",
            "select_info.searchemptyboxesdown", "select_info.random.move.snd.cancel",
            "select_info.portrait.applypal", "select_info.coopqueue", "vs_screen.orderselect.enabled",
            "demo_mode.fight.playbgm", "demo_mode.fight.stopbgm", "demo_mode.fight.bars.display",
            "demo_mode.debuginfo", "demo_mode.select.enabled", "demo_mode.vsscreen.enabled",
            "continue_screen.sounds.enabled", "victory_screen.enabled", "victory_screen.keepside.enabled",
            "victory_screen.sounds.enabled", "victory_screen.winner.teamko.enabled", "win_screen.sounds.enabled",
            "default_ending.enabled", "end_credits.enabled", "option_info.menu.tween.snap",
            "option_info.menu.tween.wrap.snap", "option_info.menu.item.uppercase",
            "option_info.menu.item.tween.snap", "option_info.menu.item.tween.wrap.snap",
            "option_info.menu.boxcursor.tween.snap", "option_info.menu.boxcursor.tween.wrap.snap",
            "option_info.keymenu.tween.snap", "option_info.keymenu.tween.wrap.snap",
            "option_info.keymenu.item.uppercase", "option_info.keymenu.item.tween.snap",
            "option_info.keymenu.item.tween.wrap.snap", "option_info.keymenu.boxcursor.tween.snap",
            "option_info.keymenu.boxcursor.tween.wrap.snap", "replay_info.menu.tween.snap",
            "replay_info.menu.tween.wrap.snap", "replay_info.menu.item.uppercase",
            "replay_info.menu.item.tween.snap", "replay_info.menu.item.tween.wrap.snap",
            "replay_info.menu.boxcursor.tween.snap", "replay_info.menu.boxcursor.tween.wrap.snap",
            "attract_mode.enabled", "attract_mode.menu.tween.snap", "attract_mode.menu.tween.wrap.snap",
            "attract_mode.menu.item.uppercase", "attract_mode.menu.item.tween.snap",
            "attract_mode.menu.item.tween.wrap.snap", "attract_mode.menu.boxcursor.tween.snap",
            "attract_mode.menu.boxcursor.tween.wrap.snap", "attract_mode.menu.boxbg.visible",
            "challenger_info.enabled", "dialogue_info.enabled", "hiscore_info.enabled",
            "hiscore_info.title.uppercase", "hiscore_info.item.rank.tween.snap",
            "hiscore_info.item.rank.tween.wrap.snap", "hiscore_info.item.rank.uppercase",
            "hiscore_info.item.result.tween.snap", "hiscore_info.item.result.tween.wrap.snap",
            "hiscore_info.item.result.uppercase", "hiscore_info.item.name.tween.snap",
            "hiscore_info.item.name.tween.wrap.snap", "hiscore_info.item.face.applypal");
        Number(5, null, "title_info.menu.window.visibleitems", "select_info.columns",
            "attract_mode.menu.window.visibleitems");
        Flag(true, "title_info.menu.boxcursor.visible", "title_info.menu.title.uppercase",
            "select_info.palmenu.random.applypal", "select_info.teammenu.move.wrapping", "demo_mode.enabled",
            "continue_screen.enabled", "continue_screen.legacymode.enabled", "continue_screen.gameover.enabled",
            "game_over_screen.enabled", "victory_screen.cpu.enabled", "victory_screen.vs.enabled",
            "win_screen.enabled", "option_info.menu.boxcursor.visible", "option_info.menu.boxbg.visible",
            "option_info.menu.title.uppercase", "option_info.keymenu.boxcursor.visible",
            "option_info.keymenu.boxbg.visible", "option_info.keymenu.title.uppercase",
            "replay_info.menu.boxcursor.visible", "replay_info.menu.boxbg.visible",
            "replay_info.menu.title.uppercase", "attract_mode.menu.boxcursor.visible",
            "attract_mode.menu.title.uppercase", "hiscore_info.item.name.uppercase");
        Art(1, "title_info.menu.arrow.up", "title_info.menu.arrow.down", "title_info.loading.wait",
            "select_info.cell.bg", "select_info.cell.random", "select_info.cell.slot", "select_info.stage.portrait",
            "select_info.stage.portrait.bg", "select_info.stage.portrait.random",
            "select_info.stage.portrait.loading", "select_info.portrait", "select_info.portrait.loading",
            "vs_screen.stage.portrait", "vs_screen.stage.portrait.bg", "vs_screen.stage.portrait.loading",
            "vs_screen.loading", "vs_screen.loading.done", "vs_screen.loading.wait", "continue_screen.counter",
            "option_info.menu.arrow.up", "option_info.menu.arrow.down", "option_info.keymenu.arrow.up",
            "option_info.keymenu.arrow.down", "replay_info.menu.arrow.up", "replay_info.menu.arrow.down",
            "attract_mode.menu.arrow.up", "attract_mode.menu.arrow.down", "challenger_info.bg",
            "dialogue_info.p1.bg", "dialogue_info.p1.face", "dialogue_info.p1.face.active",
            "dialogue_info.p1.active", "dialogue_info.p2.bg", "dialogue_info.p2.face.active",
            "dialogue_info.p2.active", "hiscore_info.item.rank.cursor", "hiscore_info.item.result.cursor",
            "hiscore_info.item.name.cursor", "hiscore_info.item.face", "hiscore_info.item.face.bg",
            "hiscore_info.item.face.unknown");
        Number(0, null, "titlebgdef.startlayer", "select_info.portrait.draworder", "select_info.paletteselect",
            "selectbgdef.startlayer", "vs_screen.timer.displaytime", "versusbgdef.startlayer",
            "continue_screen.counter.starttime", "continue_screen.counter.endtime",
            "continue_screen.counter.skipstart", "continue_screen.counter.end.skiptime",
            "victory_screen.fadein.time", "victory_screen.winquote.displaytime", "win_screen.state.time",
            "win_screen.wintext.displaytime", "option_info.keymenu.window.visibleitems", "optionbgdef.startlayer",
            "replaybgdef.startlayer", "attractbgdef.startlayer", "challenger_info.fadein.time",
            "challenger_info.time", "challenger_info.pause.time", "challenger_info.snd.time",
            "challenger_info.text.displaytime", "challenger_info.bg.displaytime", "dialogue_info.starttime",
            "dialogue_info.endtime", "dialogue_info.switchtime", "dialogue_info.skiptime",
            "hiscore_info.item.face.draworder");
        Number(2, null, "select_info.rows", "select_info.stage.active.switchtime",
            "victory_screen.winquote.textdelay", "dialogue_info.p1.text.textdelay",
            "dialogue_info.p2.text.textdelay");
        Number(4, null, "select_info.cell.random.switchtime", "select_info.palmenu.random.switchtime");
        Number(1, null, "select_info.stage.randomselect", "demo_mode.intro.waitcycles", "hiscore_info.item.face.num");
        Number(60, null, "select_info.timer.framespercount", "vs_screen.done.time", "attract_mode.start.timer.count",
            "attract_mode.start.timer.framespercount", "hiscore_info.timer.framespercount");
        Number(15, null, "vs_screen.fadein.time", "vs_screen.fadeout.time", "victory_screen.fadeout.time");
        Number(150, null, "vs_screen.time");
        Number(6, 60, "vs_screen.timer.framespercount");
        Number(50, null, "demo_mode.fadein.time", "demo_mode.fadeout.time", "hiscore_info.fadein.time",
            "hiscore_info.fadeout.time");
        Number(600, null, "demo_mode.title.waittime", "attract_mode.start.time");
        Number(1500, null, "demo_mode.fight.endtime");
        Number(8, null, "continue_screen.fadein.time");
        Number(120, null, "continue_screen.fadeout.time");
        Number(1, 0, "continuebgdef.startlayer", "victorybgdef.startlayer", "winbgdef.startlayer",
            "challengerbgdef.startlayer", "hiscorebgdef.startlayer");
        Number(300, null, "victory_screen.time", "win_screen.pose.time", "hiscore_info.window.width");
        Number(32, null, "win_screen.fadein.time");
        Number(64, null, "win_screen.fadeout.time", "challenger_info.fadeout.time");
        Number(13, null, "option_info.menu.window.visibleitems", "replay_info.menu.window.visibleitems");
        Number(30, null, "attract_mode.start.insert.blinktime", "attract_mode.start.press.blinktime",
            "hiscore_info.done.time");
        Art(-1, "dialogue_info.p2.face");
        Number(360, null, "hiscore_info.time");
        Number(3, null, "hiscore_info.item.rank.active.switchtime", "hiscore_info.item.result.active.switchtime",
            "hiscore_info.item.name.active.switchtime");
        Number(99, null, "hiscore_info.timer.count");

        for (int seat = 1; seat <= 8; seat++)
        {
            bool left = (seat & 1) != 0;
            int order = 3 - (seat - 1) / 2;
            Flag(!left, $"select_info.p{seat}.cursor.blink");
            Number(left ? 0 : 3, null, $"select_info.p{seat}.cursor.switchtime");
            Flag(false, $"select_info.p{seat}.cursor.tween.snap", $"select_info.p{seat}.cursor.tween.wrap.snap",
                $"select_info.p{seat}.cursor.reset", $"select_info.p{seat}.face.applypal",
                $"select_info.p{seat}.face.done.applypal", $"select_info.p{seat}.face.padding",
                $"select_info.p{seat}.face2.applypal", $"select_info.p{seat}.face2.done.applypal",
                $"select_info.p{seat}.face2.padding", $"select_info.p{seat}.teammenu.item.tween.snap",
                $"select_info.p{seat}.teammenu.item.tween.wrap.snap", $"select_info.p{seat}.teammenu.item.uppercase",
                $"select_info.p{seat}.palmenu.preview.applypal", $"vs_screen.p{seat}.applypal",
                $"vs_screen.p{seat}.done.applypal", $"vs_screen.p{seat}.padding",
                $"vs_screen.p{seat}.face2.applypal", $"vs_screen.p{seat}.face2.done.applypal",
                $"vs_screen.p{seat}.face2.padding", $"victory_screen.p{seat}.applypal",
                $"victory_screen.p{seat}.done.applypal", $"victory_screen.p{seat}.padding",
                $"victory_screen.p{seat}.lose.applypal", $"victory_screen.p{seat}.lose.done.applypal",
                $"victory_screen.p{seat}.lose.padding");
            Flag(true, $"select_info.p{seat}.cursor.persist");
            Art(left ? 1 : -1, $"select_info.p{seat}.face", $"select_info.p{seat}.face.done",
                $"select_info.p{seat}.face2", $"select_info.p{seat}.face2.done",
                $"select_info.p{seat}.palmenu.preview", $"vs_screen.p{seat}", $"vs_screen.p{seat}.done",
                $"vs_screen.p{seat}.face2", $"vs_screen.p{seat}.face2.done", $"victory_screen.p{seat}");
            Number(order, null, $"select_info.p{seat}.face.draworder", $"select_info.p{seat}.face.done.draworder",
                $"select_info.p{seat}.face2.draworder", $"select_info.p{seat}.face2.done.draworder",
                $"vs_screen.p{seat}.draworder", $"vs_screen.p{seat}.done.draworder",
                $"vs_screen.p{seat}.face2.draworder", $"vs_screen.p{seat}.face2.done.draworder",
                $"victory_screen.p{seat}.draworder");
            Art(1, $"select_info.p{seat}.face.random", $"select_info.p{seat}.face.loading",
                $"select_info.p{seat}.face.slot", $"select_info.p{seat}.face2.random",
                $"select_info.p{seat}.face2.loading", $"select_info.p{seat}.face2.slot",
                $"select_info.p{seat}.teammenu.selftitle", $"select_info.p{seat}.teammenu.enemytitle",
                $"select_info.p{seat}.teammenu.value.icon", $"select_info.p{seat}.teammenu.value.empty.icon",
                $"select_info.p{seat}.teammenu.item.cursor", $"select_info.p{seat}.palmenu.bg",
                $"vs_screen.p{seat}.random", $"vs_screen.p{seat}.loading", $"vs_screen.p{seat}.slot",
                $"vs_screen.p{seat}.face2.random", $"vs_screen.p{seat}.face2.loading",
                $"vs_screen.p{seat}.face2.slot", $"vs_screen.p{seat}.icon", $"vs_screen.p{seat}.icon.done",
                $"vs_screen.p{seat}.value.icon", $"vs_screen.p{seat}.value.empty.icon",
                $"victory_screen.p{seat}.done", $"victory_screen.p{seat}.random", $"victory_screen.p{seat}.loading",
                $"victory_screen.p{seat}.slot", $"victory_screen.p{seat}.lose", $"victory_screen.p{seat}.lose.done",
                $"victory_screen.p{seat}.lose.random", $"victory_screen.p{seat}.lose.loading",
                $"victory_screen.p{seat}.lose.slot");
            Number(1, null, $"select_info.p{seat}.face.num", $"select_info.p{seat}.face2.num",
                $"vs_screen.p{seat}.num", $"vs_screen.p{seat}.face2.num", $"victory_screen.p{seat}.num");
            Text($"select_info.p{seat}.name", $"select_info.p{seat}.teammenu.item",
                $"select_info.p{seat}.teammenu.item.active", $"select_info.p{seat}.teammenu.item.active2",
                $"select_info.p{seat}.palmenu.number", $"select_info.p{seat}.palmenu.text",
                $"vs_screen.p{seat}.name", $"victory_screen.p{seat}.name");
            Number(4, null, $"select_info.p{seat}.name.num", $"vs_screen.p{seat}.name.num");
            Number(2, null, $"select_info.p{seat}.teammenu.item.active.switchtime");
            Number(3, null, $"select_info.p{seat}.palmenu.preview.draworder");
            Number(0, null, $"victory_screen.p{seat}.done.draworder", $"victory_screen.p{seat}.lose.draworder",
                $"victory_screen.p{seat}.lose.done.draworder", $"victory_screen.p{seat}.lose.num");
            Number(256, null, $"victory_screen.p{seat}.lose.brightness");
        }
        return fields.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
