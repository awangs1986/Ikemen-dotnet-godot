using System.Globalization;
using System.Linq;
using Ikemen.Core;
using Ikemen.Core.Combat;

public partial class VersusMode
{
    private RandomTestSelection? randomTestSelection;
    private bool randomTesting, randomTestReturning, completingRandomTestReturn;
    private string? randomTestReturnGroup;

    private void FinishRandomTestReturn()
    {
        completingRandomTestReturn = false;
        randomTestReturning = false;
        randomTestReturnGroup = null;
        ShowTitle();
    }

    private void OpenRandomTest()
    {
        randomTestSelection ??= new(Startup);
        if (!randomTestSelection.CanStart)
        {
            ShowTitle();
            screenpackMenu!.Report("RandomTest requires a playable fighter and a stage.");
            return;
        }
        randomTesting = true;
        LaunchRandomTestMatch();
    }

    private void LaunchRandomTestMatch()
    {
        if (battle is { } previous)
        {
            demoSelection!.ResumeFromMatch(previous.RngState);
            previous.Dispose();
        }
        // RandomTest draws its lineup from the title stream and passes the resulting state into the fight.
        var next = randomTestSelection!.Next(demoSelection!.RngState);
        var options = Selected(next.First[0].Definition, next.Second[0].Definition, next.Stage, 8);
        options["-p1.pal"] = next.First[0].Palette.ToString(CultureInfo.InvariantCulture);
        options["-p2.pal"] = next.Second[0].Palette.ToString(CultureInfo.InvariantCulture);

        var mode = new MatchModeContext(screenpackMatchNumber, 2)
        {
            Name = "randomtest",
            InitialWinCounts = modeWinCounts
        };
        var first = next.First.Skip(1);
        var second = next.Second.Skip(1);
        var selection = QuickVersusMatch.LoadSelected(Startup, options, default, mode,
            next.TeamMode == TeamMode.Turns ? first.Select(pick => new TurnsReserve(pick.Definition, pick.Palette)).ToArray() : null,
            next.TeamMode == TeamMode.Turns ? second.Select(pick => new TurnsReserve(pick.Definition, pick.Palette)).ToArray() : null,
            next.TeamMode == TeamMode.Simul ? first.Select(pick => new SimulPartner(pick.Definition, pick.Palette, 8)).ToArray() : null,
            next.TeamMode == TeamMode.Simul ? second.Select(pick => new SimulPartner(pick.Definition, pick.Palette, 8)).ToArray() : null,
            next.TeamMode == TeamMode.Tag ? first.Select(pick => new TagPartner(pick.Definition, pick.Palette, 8)).ToArray() : null,
            next.TeamMode == TeamMode.Tag ? second.Select(pick => new TagPartner(pick.Definition, pick.Palette, 8)).ToArray() : null);
        screenpackMenu!.Hide();
        battle = new VersusBattle(this, Startup, selection, devices, displayHud: true,
            // The original RandomTest starts the fight after the dispatching presentation.
            battleSeed: next.BattleSeed, preMatchTime: unchecked(completedSessionFrames + 1),
            music: music, screenpackAssets: screenpackAssets,
            debugState: fightDebugState);
    }
}
