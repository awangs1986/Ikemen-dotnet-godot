using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;

public partial class VersusMode
{
    private readonly Dictionary<string, (ScreenpackPauseMenu Artwork, ScreenpackMenuKeys Keys)> pauseMenus = new(StringComparer.Ordinal);
    private MatchPause? matchPause;

    private bool HandleMatchPause(InputEvent input)
    {
        if (matchPause is { } active)
        {
            // debug.lua:40 / input.go:135-141: Shift+F4 reloads, closes the pause menu and resets training even while paused.
            if (battle is { IsComplete: false } pausedLive && pausedLive.HandleDebugReloadInput(input))
                return true;
            try { active.HandlePress(input); }
            catch (StartupConfigurationSaveException error) { Fail(error); }
            return true;
        }
        if (battle is not { IsComplete: false } live || demo) return false;
        if (exitAfterMatch && !live.UsesFullScreenpack) return false;

        string mode = live.ModeName ?? "";
        if (!pauseMenus.TryGetValue(mode, out var settings))
        {
            var artwork = ScreenpackPauseMenu.Load(Startup, mode);
            settings = (artwork, ScreenpackMenuKeys.Load(Startup, artwork.Section, ScreenpackPauseMenu.DefaultSection));
            pauseMenus.Add(mode, settings);
        }
        bool escape = input is InputEventKey { Keycode: Key.Escape, Echo: false };
        if (randomTesting)
        {
            if (!escape && !devices.MatchesAnyPress(input, settings.Keys.Cancel)) return false;
            live.RequestInterruption();
            return true;
        }
        if (escape && Startup.Configuration.GetValue("Config", "EscOpensMenu").ToLowerInvariant() is "0" or "f" or "false")
            return false;
        if (!escape && !devices.MatchesAnyPress(input, settings.Keys.Cancel)) return false;
        // The same extra UI input pass also suppresses the mapped menu edge before Motif.act opens pause.
        if (!escape && live.SampledFightStoryboard && devices.MatchesAnyPress(input, settings.Keys.Cancel & InputBits.M))
            return true;
        if (!settings.Artwork.Enabled) return true;

        live.ClosePauseMenu = CloseMatchPause;
        live.BeginMatchPause(Startup.Configuration.PauseMasterVolume);
        matchPause = new(this, Startup, devices, live, settings.Artwork, settings.Keys,
            CloseMatchPause, exitAfterMatch ? QuitPausedQuickMatch : ChangePausedFighters,
            exitAfterMatch ? QuitPausedQuickMatch : ShowTitle);
        Acceptance?.ObservePauseOpened();
        return true;
    }

    private void QuitPausedQuickMatch()
    {
        battle?.WriteInterruptedLog();
        QuitAfterQuickMatch();
    }

    private void CloseMatchPause()
    {
        if (matchPause is not { } active) return;
        matchPause = null;
        active.Dispose();
        if (battle is { } resumedLive) resumedLive.ClosePauseMenu = null;
        battle?.EndMatchPause();
        Acceptance?.ObservePauseClosed();
    }

    private void ChangePausedFighters()
    {
        CloseMatchPause();
        modeWinCounts = default;
        PreserveLocalSelectionRandomState();
        battle!.Dispose();
        battle = null;
        if (teamVersusRound is { } team) OpenTeamVersus(team.Mode, team.Selection);
        else if (watchRound is { } watch) OpenWatch(watch);
        else if (freeBattleRound is { } freeBattle) OpenFreeBattle(freeBattle);
        else if (trainingRound is { } training)
        {
            // Upstream default.lua:1-5 + start.lua:1842 write zeroed training stats when launchFight returns.
            SaveVersusStatistics(Startup, training, finished: null, winner: 0, elapsedTicks: 0, mode: "training");
            OpenTraining(training);
        }
        else if (bonus is not null) OpenBonusSelection(bonusRound);
        else if (arcade is { } campaign) campaign.ReturnFromVersus();
        else if (survival is { } run)
        {
            survival = null;
            OpenSurvival(run.IsCooperative);
        }
        else ShowSelection();
    }
}
