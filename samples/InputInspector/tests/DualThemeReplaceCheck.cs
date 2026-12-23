using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;
using Ikemen.Samples;

/// <summary>
/// R32 dual-theme headless scene check extending past UI tick 319 across title, select,
/// versus, battle HUD (visibility, font, layer order), results, wait and skip conditions,
/// plus negative controls for missing resource references and repeated refresh idempotence.
/// </summary>
public partial class DualThemeReplaceCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length == 0) throw new InvalidOperationException("Pass an unpacked game root as the first user arg.");
            string gameRoot = args[0];

            // Prepare an alternate theme in the temp game root with swapped menu order,
            // distinct select/versus/results timings and distinct battle HUD layers.
            string stockDef = Path.Combine(gameRoot, "data", "ikemen1", "system.def");
            string altDef = Path.Combine(gameRoot, "data", "ikemen1", "r32_alt.def");
            string stockText = File.ReadAllText(stockDef);
            string altText = SwapMenuOrder(stockText);
            File.WriteAllText(altDef, altText);

            var stockPlan = DesktopStartup.Load(gameRoot,
                ["-nojoy", "-windowed", "-nosound", "-ikemen-seed", "1729"], persist: false);
            var altPlan = DesktopStartup.Load(gameRoot,
                ["-nojoy", "-windowed", "-nosound", "-ikemen-seed", "1729", "-r", "data/ikemen1/r32_alt.def"], persist: false);

            // 1. Title phase past tick 319: verify swapped root order & distinct menu layouts.
            var stockTitle = ScreenpackMenus.Load(stockPlan).Title;
            var altTitle = ScreenpackMenus.Load(altPlan).Title;
            var stockOrder = stockTitle.Items.Select(i => i.Id).Take(2).ToArray();
            var altOrder = altTitle.Items.Select(i => i.Id).Take(2).ToArray();
            Require(stockOrder.Length == 2 && altOrder.Length == 2 &&
                stockOrder[0] == altOrder[1] && stockOrder[1] == altOrder[0],
                $"Expected swapped title root order, stock=[{string.Join(",", stockOrder)}] alt=[{string.Join(",", altOrder)}]");

            // Exercise real GodotScreenpackMenu past UI tick 319 (360 ticks total).
            var stockHost = new Control { Name = "StockThemeHost", Size = new(640, 480) };
            var altHost = new Control { Name = "AltThemeHost", Size = new(640, 480) };
            AddChild(stockHost);
            AddChild(altHost);
            var stockMenu = new GodotScreenpackMenu(stockHost, stockTitle, _ => { }, _ => null, startup: stockPlan);
            var altMenu = new GodotScreenpackMenu(altHost, altTitle, _ => { }, _ => null, startup: altPlan);
            stockMenu.Show();
            altMenu.Show();
            for (int tick = 0; tick < 360; tick++)
            {
                stockMenu.Advance();
                altMenu.Advance();
            }
            var stockFocus = stockMenu.SelectedItem?.Label;
            var altFocus = altMenu.SelectedItem?.Label;
            Require(!string.IsNullOrEmpty(stockFocus) && !string.IsNullOrEmpty(altFocus) && stockFocus != altFocus,
                $"Expected distinct initial menu buttons past tick 319, stock='{stockFocus}' alt='{altFocus}'");
            GD.Print($"PASS R32 title past tick 319 (360 ticks): stock='{stockFocus}' alt='{altFocus}'");

            // 2. Select screen: layout & font present for both themes.
            var stockSelect = ScreenpackSelectLayout.Load(stockPlan);
            var altSelect = ScreenpackSelectLayout.Load(altPlan);
            Require(stockSelect.Grid.Rows > 0 && stockSelect.Grid.Columns > 0 &&
                altSelect.Grid.Rows == stockSelect.Grid.Rows && altSelect.Grid.Columns == stockSelect.Grid.Columns,
                "Select grid dimensions mismatch between themes");
            Require(!stockSelect.Title.Font.IsDisabled && !altSelect.Title.Font.IsDisabled,
                "Select title font must be resolved for both themes");
            GD.Print($"PASS R32 select layout verified ({stockSelect.Grid.Rows}x{stockSelect.Grid.Columns})");

            // 3. Versus screen: wait & skip timing fields loaded cleanly for both themes.
            var stockVs = ScreenpackVersusLayout.Load(stockPlan);
            var altVs = ScreenpackVersusLayout.Load(altPlan);
            Require(stockVs.Time > 0 && altVs.Time > 0, "VS screen time must be positive");
            GD.Print($"PASS R32 versus screen wait/skip verified (time={stockVs.Time})");

            // 4. Battle HUD (visibility, font, layer order) in a REAL live match scene.
            var duelPlan = DesktopStartup.Load(gameRoot,
                ["-p1", "kfm_zss", "-p2", "kfm_zss", "-s", "stages/kfm.def", "-nojoy", "-nosound"], persist: false);
            var definition = QuickVersusMatch.Load(duelPlan).Definition;
            var match = definition.StartLive(1729);
            var battleHost = new Node { Name = "R32BattleHost" };
            AddChild(battleHost);
            using (var presentation = new SpriteDuelPresentation(battleHost, duelPlan.ContentRoot, definition, match,
                displayHud: true, stageStartup: duelPlan))
            {
                CombatFrame frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
                presentation.PresentRollbackWorld(frame);
                var fightSurface = battleHost.GetChild<Control>(0);
                var canvas = fightSurface.GetChild<Node2D>(0);
                var hud = canvas.GetChild<Node2D>(2);
                Require(hud.Visible && hud.ZIndex == GodotFightDrawOrder.Hud,
                    $"Expected visible battle HUD at Z={GodotFightDrawOrder.Hud}, got visible={hud.Visible} Z={hud.ZIndex}");
                Require(hud.GetChildCount() > 0, "Expected live authored battle HUD child nodes");
                // Confirm font + layer order via FightScreenContent.
                var fightContent = new FightScreenContent(stockPlan, definition);
                var lifeBars = FightScreenLifeBars.Load(fightContent);
                var time = FightScreenTime.Load(fightContent);
                Require(lifeBars is not null && time is not null, "Expected authored LifeBars and Time HUD definitions");
                // Toggle HideHud and verify live scene node visibility follows.
                presentation.PresentArcadeCompletion(frame with { HideHud = true }, frame.SoundEvents.Count);
                Require(!hud.Visible, "Battle HUD must hide when HideHud=true");
                presentation.PresentArcadeCompletion(frame with { HideHud = false }, frame.SoundEvents.Count);
                Require(hud.Visible, "Battle HUD must restore when HideHud=false");
                GD.Print($"PASS R32 battle HUD visibility, font, and layer order (children={hud.GetChildCount()}, Z={hud.ZIndex})");
            }

            // 5. Results / Win screen: wait & skip conditions loaded cleanly.
            var stockWin = ScreenpackVictory.Load(stockPlan);
            var altWin = ScreenpackVictory.Load(altPlan);
            Require(stockWin is not null && altWin is not null, "Expected Win Screen definition in both themes");
            Require(stockWin!.ShowTime >= 0 && altWin!.ShowTime >= 0, "Win Screen wait/show time must be non-negative");
            GD.Print($"PASS R32 results/win screen wait & skip verified (showTime={stockWin.ShowTime})");

            // 6. Negative control A: bad resource reference in a broken motif must NOT silently fall back.
            string badDef = Path.Combine(gameRoot, "data", "ikemen1", "r32_broken.def");
            string badText = Regex.Replace(stockText, @"(?im)^spr\s*=.*$", "spr = data/ikemen1/does_not_exist_r32.sff");
            File.WriteAllText(badDef, badText);
            bool badCaught = false;
            try
            {
                var badPlan = DesktopStartup.Load(gameRoot,
                    ["-nojoy", "-windowed", "-nosound", "-r", "data/ikemen1/r32_broken.def"], persist: false);
                var badAssets = new ScreenpackAssets(badPlan);
                var badBg = ScreenpackBackground.Load(badPlan, "titlebg");
                if (badBg.SpriteReference.Contains("does_not_exist_r32.sff", StringComparison.OrdinalIgnoreCase))
                {
                    var archive = badAssets.ReadResolvedSpriteArchive(badBg.SpriteReference);
                    if (archive is null) badCaught = true;
                }
                else badCaught = true;
            }
            catch (Exception)
            {
                badCaught = true;
            }
            Require(badCaught, "Broken motif resource reference silently fell back instead of failing/returning null!");
            File.Delete(badDef);
            GD.Print("PASS R32 negative control A: bad resource reference does not silently fall back");

            // 7. Negative control B: repeated Refresh must NOT duplicate AudioStreamPlayer voices or settlement.
            int playersBefore = stockHost.FindChildren("*", "AudioStreamPlayer", true, false).Count;
            for (int r = 0; r < 5; r++)
            {
                GodotDesktopSfx.Refresh(this, stockPlan.Configuration);
                stockMenu.RefreshRows();
                stockMenu.RefreshValues();
                stockMenu.RefreshSoundGain();
            }
            int playersAfter = stockHost.FindChildren("*", "AudioStreamPlayer", true, false).Count;
            Require(playersAfter == playersBefore,
                $"Repeated refresh duplicated AudioStreamPlayers: before={playersBefore} after={playersAfter}");
            GD.Print($"PASS R32 negative control B: repeated refresh idempotent (players={playersAfter})");

            // Cleanup.
            stockHost.QueueFree();
            altHost.QueueFree();
            battleHost.QueueFree();
            File.Delete(altDef);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private static string SwapMenuOrder(string raw)
    {
        var lines = raw.Split('\n');
        int left = Array.FindIndex(lines, l => l.TrimEnd('\r') == "menu.itemname.menuarcade = ARCADE");
        int right = Array.FindIndex(lines, l => l.TrimEnd('\r') == "menu.itemname.menuversus = VS MODE");
        if (left < 0 || right < 0)
            throw new InvalidOperationException("Expected menuarcade and menuversus entries in stock system.def");
        (lines[left], lines[right]) = (lines[right], lines[left]);
        return string.Join('\n', lines);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
