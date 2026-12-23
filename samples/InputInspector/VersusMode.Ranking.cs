// Ikemen GO v1.0.0 main.lua: f_hiscoreDisplay and f_demoStart.
// See ../../src/Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class VersusMode
{
    private (TimeAttackRanking Screen, GodotScreenpackBackdrop Background, Action Complete, bool FromDemo)? menuRanking;

    private bool OpenMenuRanking(GodotScreenpackMenu view)
    {
        if (view.SelectedItem is not { } item) return false;
        string mode = item.Id == "teamarcade" ? "arcade" : item.Id;
        string defaultRanking = mode switch
        {
            "timeattack" => "time",
            "survival" or "survivalcoop" or "netplaysurvivalcoop" => "win",
            _ => "score",
        };
        var layout = new ScreenpackTimeAttackRanking(Startup, mode, defaultRanking);
        if (!layout.Enabled) return false;
        try
        {
            var records = CampaignRunStatistics.ReadPublishedTable(Startup, mode);
            if (records is null) return false;
            ShowReadOnlyRanking(layout, records, () =>
            {
                view.Resume();
                music.PlayMotif("title", clearWhenUndefined: true);
            });
            view.PlayConfirm();
            music.PlayMotif("hiscore", clearWhenUndefined: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            HideMenu();
            view.Report(error.Message);
        }
        return true;
    }

    private bool OpenDemoRanking(Action complete)
    {
        var layout = new ScreenpackTimeAttackRanking(Startup, "arcade", "score");
        if (!layout.Enabled) return false;
        IReadOnlyList<PublishedRankingRecord> records;
        try
        {
            // The idle loop opens the table even before the first Arcade score is saved.
            records = CampaignRunStatistics.ReadPublishedTable(Startup, "arcade") ?? [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            GD.Print($"Warning: {error.Message}");
            records = [];
        }
        ShowReadOnlyRanking(layout, records, complete, fromDemo: true);
        Acceptance?.ObservePublishedDemoRanking(layout.VisibleRows > 0 ? records.Take(layout.VisibleRows) : records);
        music.PlayMotif("hiscore", demoSelection!);
        return true;
    }

    private void ShowReadOnlyRanking(ScreenpackTimeAttackRanking layout, IReadOnlyList<PublishedRankingRecord> records, Action complete,
        bool fromDemo = false) => ShowMenuRanking(layout, records, place: -1, _ => { }, complete, fromDemo);

    private void ShowMenuRanking(ScreenpackTimeAttackRanking layout, IReadOnlyList<PublishedRankingRecord> records, int place,
        Action<string> saveName, Action complete, bool fromDemo = false, MatchMotifActivity? activity = null)
    {
        var view = screenpackMenu!;
        var roster = SelectRoster.Load(Startup);
        var background = new GodotScreenpackBackdrop(screenpackAssets!);
        var surface = MenuSurface(background: null);
        surface.Name = "MenuRanking";
        background.Attach(surface, "hiscorebg");
        var ranking = new TimeAttackRanking(surface, Startup, devices, screenpackAssets!, records,
            place, roster, view.PlayCue, saveName, layout, activity: activity);
        menuRanking = (ranking, background, complete, fromDemo);
        idleTicks = 0;
        view.Hide();
    }

    private bool AdvanceMenuRanking()
    {
        if (menuRanking is not { } ranking) return false;
        ranking.Background.Advance();
        if (!ranking.Screen.Advance()) return true;
        menuRanking = null;
        HideMenu();
        ranking.Complete();
        // runHiscore returns before refreshing its terminal frame. The intro
        // or restored menu can advance on the same UI tick.
        return false;
    }
}
