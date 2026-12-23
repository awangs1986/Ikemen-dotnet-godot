using System;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class VersusMode
{
    private sealed record VictoryScreen(VersusBattle Battle, ScreenpackVictory Layout,
        GodotScreenpackVictory View, InputBits Skip, InputBits Cancel, Action? Resume);
    private VictoryScreen? victoryScreen;
    private BackgroundMusic? victoryMotifMusic;
    private bool skipVictory, cancelVictory;

    private static bool UsesVictoryScreen(string? mode) => mode is "arcade" or "versus" or "freebattle" or "watch" or "challenger"
        or "teamcoop" or "versuscoop" or "netplayversus" or "netplayteamcoop";

    private bool TryShowVictory(VersusBattle finished, Action? resume, bool enabled = true, Func<bool>? stopBeforeOpen = null)
    {
        if (!enabled || finished.WinnerTeam is not (1 or 2) || finished.EndedAtReplayEof) return false;
        var layout = ScreenpackVictory.Load(Startup);
        int winner = finished.WinnerTeam.Value;
        if (!layout.ShowsWinner(winner, finished.ModeName)) return false;

        var winners = finished.VictoryFighters(winner, layout.FirstSide.Count, layout.IncludeKnockedOut);
        var losers = finished.VictoryFighters(3 - winner, layout.SecondSide.Count, includeKnockedOut: true);
        if (winners.FirstOrDefault() is { } leader && SelectRoster.Load(Startup).Characters.FirstOrDefault(entry =>
                string.Equals(entry.DefinitionPath, leader.Definition, StringComparison.OrdinalIgnoreCase)) is { VictoryScreen: false })
            return false;

        if (stopBeforeOpen?.Invoke() == true) return true;
        finished.SetMenuPaused(true);
        finished.OpenPostMatchOverlay(layout.CharacterSounds);
        string quote = winners.FirstOrDefault() is { Active: true } ? finished.SelectVictoryQuote(layout.Quote.Text) : layout.Quote.Text;
        finished.PresentVictoryStates(layout);
        victoryMotifMusic ??= BackgroundMusic.ForMotif(Startup);
        music.PlayMatch(finished.SelectVictoryMusic(victoryMotifMusic));

        var surface = MenuSurface(null);
        surface.Name = "VictoryScreen";
        surface.ZIndex = GodotFightDrawOrder.Hud + 16;
        victoryScreen = new(finished, layout, new(surface, screenpackAssets!, backdrop!, layout, winners, losers,
            layout.KeepSides && winner == 2, quote, screenpackMenu!.PlayCue),
            ScreenpackMenuKeys.ParseMask(layout.SkipKeys), ScreenpackMenuKeys.ParseMask(layout.CancelKeys), resume);
        finished.SetVictoryScriptState(active: true);
        skipVictory = cancelVictory = false;
        return true;
    }

    private void AdvanceVictory(TwoPlayerInputFrame? recordedInput = null, InputBits pressed = InputBits.None)
    {
        var screen = victoryScreen!;
        if (recordedInput is { } sample)
        {
            var frame = screen.Battle.StepPostMatch(sample, screen.Layout.CharacterSounds);
            screen.Battle.ObserveReplayPostmatch(frame, completedSessionFrames);
        }
        else screen.Battle.StepPostMatch(screen.Layout.CharacterSounds, completedSessionFrames, afterMotif: true);
        if (StepVictoryView(recordedInput.HasValue ? pressed : null))
        {
            ClearVictoryScreen();
            screen.Resume?.Invoke();
        }
        if (!recordedInput.HasValue) screen.Battle.CommitLocalMotifObservation();
    }

    private bool StepVictoryView(InputBits? pressed)
    {
        var screen = victoryScreen!;
        if (pressed is { } sample)
        {
            skipVictory = (sample & screen.Skip) != 0;
            cancelVictory = (sample & screen.Cancel) != 0;
        }
        // System.action advances the actors before MotifVictory.step reads the sample.
        bool finished = screen.View.Advance(skipVictory, cancelVictory);
        skipVictory = cancelVictory = false;
        return finished;
    }

    private void ClearVictoryScreen()
    {
        if (victoryScreen is not { } screen) return;
        screen.Battle.SetVictoryScriptState(active: false);
        victoryScreen = null;
        HideMenu();
    }

    private void HandleVictoryInput(InputEvent input)
    {
        var screen = victoryScreen!;
        if (input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false } ||
            Press(screen.Cancel))
            cancelVictory = true;
        else if (Press(screen.Skip))
            skipVictory = true;

        bool Press(InputBits buttons) => screen.Battle.ModeName == "versuscoop"
            ? devices.MatchesAnyPress(input, buttons)
            : devices.MatchesPress(input, buttons);
    }
}
