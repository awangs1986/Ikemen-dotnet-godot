using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class MatchAssetReloadChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string first = "chars/hit-confirm/asset-reload-start.def";
        const string replacement = "chars/hit-confirm/asset-reload-next.def";
        const string replacementStage = "stages/asset-reload-arena.def";
        string definition = File.ReadAllText(Path.Combine(game, original.Player1));
        var script = definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = asset-reload.zss");
        File.WriteAllText(Path.Combine(game, first), script);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/asset-reload.zss"), """
            [StateDef -4]
            if PlayerNo = 1 && RoundState = 2 && InputTime(a) = 1 {
                var(32) := 71;
                fvar(32) := 2.5;
                Map(ReloadValue) := 19;
                var(33) := Random;
                MatchRestart {
                    reload: 1, 0;
                    p1def: "chars/hit-confirm/asset-reload-next.def";
                    stagedef: "asset-reload-arena.def";
                    p1palette: 2;
                    preservevars: 1;
                }
                LifeSet { value: 17; }
            }
            """);
        var replacementScript = definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = asset-reload-next.zss");
        string nextStateFile = Path.Combine(game, "chars/hit-confirm/asset-reload-next.zss");
        const string nextStates = """
            [StateDef -4]
            DisplayToClipboard {
                text: "%d %v %d %d %d";
                params: var(32), fvar(32), Floor(Map(ReloadValue)), Floor(StageConst(ReloadMarker)), TicksPerSecond;
            }
            if PlayerNo = 1 && RoundState = 2 && InputTime(b) = 1 { MatchRestart { reload: 1; } }
            """;
        File.WriteAllText(nextStateFile, nextStates);
        File.WriteAllText(Path.Combine(game, replacementStage),
            File.ReadAllText(Path.Combine(game, original.Stage)).Replace("p1startx = -52", "p1startx = -111") +
                "\n[Constants]\nReloadMarker = 73\n");

        const int logicRate = 83;
        var assets = (original with { Player1 = first }).Load(game).WithLogicTicksPerSecond(logicRate);
        var untouched = assets.GetFighterArt(2);
        const int seed = 783, preMatchTime = 321;
        var old = assets.Start(seed, 0, 0, null, preMatchTime);
        var trigger = Step(old, InputBits.A);
        if (!old.AssetRestartPending || trigger.Player1.Life != 17 || trigger.RngState == seed)
            throw new Exception("The hard restart interrupted the triggering tick or failed to latch.");

        // The target DEF does not exist yet. Failed replacement must leave this attempt and its loaded assets intact.
        try
        {
            _ = old.RestartAssets();
            throw new Exception("An invalid restart path produced a replacement match.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("MatchRestart", StringComparison.Ordinal)) { }
        if (!old.AssetRestartPending || old.NextFrame != 1 || !ReferenceEquals(assets.GetFighterArt(2), untouched))
            throw new Exception("A failed asset replacement altered the previous attempt.");

        File.WriteAllText(Path.Combine(game, replacement), replacementScript);
        var (changed, newMatch) = old.RestartAssets();
        if (changed.Setup.Player1 != replacement || changed.Setup.Stage != replacementStage ||
            changed.Setup.Player1Palette != 2 || changed.LogicTicksPerSecond != logicRate || changed.Stage.Player1.Position.X != -111 ||
            !ReferenceEquals(untouched, changed.GetFighterArt(2)) ||
            !ReferenceEquals(untouched.Sprites, changed.GetFighterArt(1).Sprites))
            throw new Exception("The replacement did not load the selected DEF and stage or retain the shared SFF.");

        var restored = Step(newMatch);
        if (restored.Frame != 1 || restored.Round.Number != 1 || restored.Tick != 0 ||
            restored.RngState != trigger.RngState || restored.ScriptGameTime != preMatchTime ||
            restored.Player1.Life != restored.Player1.MaximumLife ||
            restored.Player1.DebugClipboard?.SingleOrDefault() != $"71 2.5 19 73 {logicRate}")
            throw new Exception("The first replacement tick did not apply the restarted attempt and preserved variables.");

        for (int attempts = 0; restored.RoundState != 2 && attempts < 120; attempts++)
            restored = Step(newMatch);
        if (restored.RoundState != 2) throw new Exception("The replacement attempt did not release control.");
        Step(newMatch, InputBits.B);
        File.WriteAllText(nextStateFile, nextStates.Replace("Floor(StageConst(ReloadMarker))",
            "Floor(StageConst(ReloadMarker)) + 1", StringComparison.Ordinal));
        var (repeated, repeatedMatch) = newMatch.RestartAssets();
        if (!ReferenceEquals(changed.Stage, repeated.Stage) || repeated.Setup.Player1 != replacement ||
            repeated.Setup.Player1Palette != 2)
            throw new Exception("A second hard reload lost the previous stage, character or palette overrides.");
        if (Step(repeatedMatch).Player1.DebugClipboard?.SingleOrDefault() != $"0 0 0 74 {logicRate}")
            throw new Exception("The selected same-DEF slot failed to recompile or retained abandoned variables.");
        Console.WriteLine("PASS MatchRestart reloads scoped assets and enters the replacement fight without consuming input");

        CheckResetMatchDoesNotLeakReloadOverrides(game, original, replacement, replacementStage);
    }

    private static void CheckResetMatchDoesNotLeakReloadOverrides(string game, MatchSetup original,
        string replacement, string replacementStage)
    {
        const string probe = "chars/hit-confirm/asset-reload-reset-leak.def";
        string definition = File.ReadAllText(Path.Combine(game, original.Player1));
        File.WriteAllText(Path.Combine(game, probe),
            definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = asset-reload-reset-leak.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/asset-reload-reset-leak.zss"), """
            [StateDef -4]
            if PlayerNo = 1 && RoundState = 2 && InputTime(x) = 1 {
                MatchRestart {
                    resetmatch: 1;
                    reload: 1, 0;
                    p1def: "chars/hit-confirm/asset-reload-next.def";
                    p1palette: 2;
                }
            }
            if PlayerNo = 1 && RoundState = 2 && InputTime(y) = 1 {
                MatchRestart {
                    stagedef: "asset-reload-arena.def";
                }
            }
            """);
        var match = (original with { Player1 = probe }).Load(game).Start(783);
        var dropped = Step(match, InputBits.X);
        if (!dropped.RoundRestarted || match.AssetRestartPending)
            throw new Exception("resetmatch=1 must take precedence over reload=1 in the same MatchRestart pass.");
        _ = Step(match);
        int roundState = 0;
        for (int i = 0; i < 120 && !match.AssetRestartPending; i++)
        {
            var frame = Step(match, i == 0 || roundState == 2 ? InputBits.Y : InputBits.None);
            roundState = frame.RoundState;
            if (roundState == 2 && match.AssetRestartPending) break;
        }
        if (!match.AssetRestartPending)
            throw new Exception("Follow-up stagedef-only MatchRestart did not schedule an asset reload.");
        var (reloaded, _) = match.RestartAssets();
        if (reloaded.Setup.Player1 != probe || reloaded.Setup.Player1Palette != original.Player1Palette ||
            reloaded.Setup.Stage != replacementStage)
            throw new Exception($"FC-03 dropped reload leaked overrides into stagedef reload: P1={reloaded.Setup.Player1}, Pal={reloaded.Setup.Player1Palette}, Stage={reloaded.Setup.Stage}.");
        Console.WriteLine("PASS FC-03 resetmatch=1 discards dropped reloadSlots and assetOverrides without leaking into later reloads");
    }

    private static CombatFrame Step(FightingMatch match, InputBits first = InputBits.None) =>
        match.Step(new(match.NextFrame, first, InputBits.None));
}
