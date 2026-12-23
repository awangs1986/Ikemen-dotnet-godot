using System.IO.Compression;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ArcadeMusicChecks
{
    private const string Player = "chars/hit-confirm/robot.def";
    private const string Opponent = "chars/hit-confirm/fighter.def";
    private const string Stage = "stages/robot-duel.def";

    internal static void Run(string game)
    {
        string root = Path.Combine(game, "arcade-music");
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "duel.zip"), root);
        File.AppendAllText(Path.Combine(root, "reference/system.def"), "\n[Files]\nselect = select.def\n");
        string stagePath = Path.Combine(root, Stage);
        string stage = File.ReadAllText(stagePath);
        string rosterPath = Path.Combine(root, "reference/select.def");
        File.AppendAllText(stagePath, "\n[Music]\nround1.bgmusic = from-stage-def.wav\n");
        File.WriteAllText(rosterPath, $"""
            [Characters]
            {Player}, order = 0
            {Opponent}, {Stage}, order = 1, round1.music = from-opponent.wav
            [ExtraStages]
            {Stage}, round1.music = from-stage-row.wav
            [Options]
            arcade.maxmatches = 1
            """);

        var startup = DesktopStartup.Load(root, ["-config", "reference/config.ini"], persist: false);
        var encounter = ArcadeCampaignDefinition.Load(startup).Start(Player, 783).Current!;
        var battle = Start(startup, encounter);
        if (battle.StageMusic?.FileName != "from-opponent.wav")
            throw new Exception($"Arcade should start with the opponent row's round cue, got {battle.StageMusic?.FileName}.");
        Console.WriteLine("PASS Arcade selects the CPU roster row's round music before the stage music");

        File.WriteAllText(stagePath, stage);
        File.WriteAllText(rosterPath, $"""
            [Characters]
            {Player}, order = 0, victory.music = first-selection.wav
            {Player}, order = 0, victory.music = second-selection.wav
            {Opponent}, {Stage}, order = 1
            [ExtraStages]
            {Stage}, round1.music = first-stage-row.wav
            {Stage}, round1.music = assigned-stage-row.wav
            [Options]
            arcade.maxmatches = 1
            """);
        File.AppendAllText(Path.Combine(root, "chars/hit-confirm/moves.cns"), """

            [Statedef -2]
            [State -2, Set up a winner at timeout]
            type = LifeSet
            trigger1 = RoundState = 2 && TeamSide = 2
            value = 1

            """);
        var roster = SelectRoster.Load(startup);
        var choices = roster.Characters.Where(character => character.DefinitionPath == Player).ToArray();
        var definition = new ArcadeCampaignDefinition(roster);
        var campaign = definition.StartSelected(choices[1], 783, remainingContinues: 1, playerPalette: 1);
        ExpectCues(campaign.Current!, "second-selection.wav");
        campaign.RecordResult(playerWon: false);
        campaign.CommitContinue();
        if (campaign.ContinuesRemaining != 0 || campaign.State != ArcadeCampaignState.Continue)
            throw new Exception("Accepting the last credit should spend it before character reselection.");
        campaign.ResolveSelectedContinue(choices[0], 1);
        if (campaign.ContinuesRemaining != 0 || campaign.State != ArcadeCampaignState.Playing)
            throw new Exception("Character reselection should resume the paid retry even with no credits left.");
        ExpectCues(campaign.Current!, "first-selection.wav");

        var quickRetry = definition.StartSelected(choices[0], 783, remainingContinues: 2, playerPalette: 1);
        quickRetry.RecordResult(playerWon: false);
        quickRetry.CommitContinue();
        quickRetry.CommitContinue();
        quickRetry.ResolveContinue(accepted: true);
        if (quickRetry.ContinuesRemaining != 1 || quickRetry.State != ArcadeCampaignState.Playing)
            throw new Exception("Accepting and directly retrying a match should spend just one credit.");
        quickRetry.RecordResult(playerWon: false);
        quickRetry.CommitContinue();
        quickRetry.ResolveContinue(accepted: true);
        if (quickRetry.ContinuesRemaining != 0 || quickRetry.State != ArcadeCampaignState.Playing)
            throw new Exception("A later loss should spend a fresh credit and allow the last direct retry.");

        var teamCampaign = definition.StartSelectedTeam(TeamMode.Turns, [(choices[0], 1), (choices[1], 2)], 783, 0);
        teamCampaign.OrderCurrentTeam([1, 0]);
        ExpectCues(teamCampaign.Current!, "second-selection.wav");
        Console.WriteLine("PASS Arcade preserves the selected character and stage rows through VS ordering and continue");

        var simul = definition.StartSelectedTeam(TeamMode.Simul, [(choices[0], 1), (choices[1], 2)],
            783, 2, opponentFormat: TeamMode.Simul, opponentSize: 2);
        var interrupted = simul.Current!;
        if (simul.CanSuspendForChallenger || !simul.CanSuspendSimulForChallenger)
            throw new Exception("Simul Challenger must stay opt-in and require a two-by-two campaign.");
        simul.SuspendForChallenger(1, 2, allowSimul: true);
        if (simul.CompleteChallengerBout(2) != 2 ||
            simul.ReselectSimulAfterChallenger([(choices[1], 5), (choices[0], 4)]) != 2)
            throw new Exception("The winning guest must control the Arcade reselect.");
        var resumed = simul.Current!;
        if (resumed.Number != interrupted.Number || resumed.Stage != interrupted.Stage ||
            resumed.Opponent != interrupted.Opponent || resumed.OpponentPalette != interrupted.OpponentPalette ||
            !ReferenceEquals(resumed.OpponentTeam, interrupted.OpponentTeam) ||
            resumed.InitialScores != interrupted.InitialScores || resumed.InitialWinStreaks != interrupted.InitialWinStreaks ||
            resumed.PlayerTeam is not { Mode: TeamMode.Simul, Members.Count: 2 } team ||
            team.Members[0].Palette != 5 || team.Members[1].Palette != 4 ||
            simul.ContinuesRemaining != 2 || simul.State != ArcadeCampaignState.Playing)
            throw new Exception("Simul Challenger must only replace the player selection, not the encounter.");
        Console.WriteLine("PASS opt-in Simul Challenger preserves the interrupted encounter and returns control to the winner");

        var tag = definition.StartSelectedTeam(TeamMode.Tag, [(choices[0], 1), (choices[1], 2)],
            783, 2, opponentFormat: TeamMode.Tag, opponentSize: 2);
        var tagInterrupted = tag.Current!;
        if (!tag.CanSuspendTeamForChallenger(TeamMode.Tag) || tag.CanSuspendTeamForChallenger(TeamMode.Simul))
            throw new Exception("Tag Challenger has to preserve the original team format.");
        tag.SuspendForTeamChallenger(1, 2, TeamMode.Tag);
        if (tag.CompleteChallengerBout(1) != 1 ||
            tag.ReselectTeamAfterChallenger(TeamMode.Tag, [(choices[1], 5), (choices[0], 4)]) != 1)
            throw new Exception("The Tag winner should control reselect exactly once.");
        if (tag.Current is not { PlayerTeam: { Mode: TeamMode.Tag, Members.Count: 2 } tagTeam } resumedTag ||
            tagTeam.Members[0].Palette != 5 || tagTeam.Members[1].Palette != 4 ||
            !ReferenceEquals(resumedTag.OpponentTeam, tagInterrupted.OpponentTeam) ||
            tagInterrupted.Stage != resumedTag.Stage || tagInterrupted.Number != resumedTag.Number ||
            tagInterrupted.InitialScores != resumedTag.InitialScores || tag.ContinuesRemaining != 2)
            throw new Exception("Tag reselect must not generate a fresh enemy, stage, score or credit.");
        Console.WriteLine("PASS Tag Challenger keeps the interrupted format and encounter during winner reselection");

        foreach (var (format, size, winner) in new[] { (TeamMode.Tag, 3, 1), (TeamMode.Simul, 4, 2) })
        {
            var originalTeam = Enumerable.Range(0, size).Select(i => (choices[i % 2], i + 1)).ToArray();
            var replacement = Enumerable.Range(0, size).Select(i => (choices[(i + 1) % 2], i + 5)).ToArray();
            var bigTeam = definition.StartSelectedTeam(format, originalTeam, 783, 2, opponentFormat: format, opponentSize: size);
            var saved = bigTeam.Current!;
            bigTeam.SuspendForTeamChallenger(1, 2, format);
            if (bigTeam.CompleteChallengerBout(winner) != winner ||
                bigTeam.ReselectTeamAfterChallenger(format, replacement) != winner ||
                bigTeam.Current is not { PlayerTeam: { } replacements } restored ||
                replacements.Mode != format || replacements.Members.Count != size ||
                !replacements.Members.Select(m => m.Palette).SequenceEqual(replacement.Select(p => p.Item2)) ||
                !ReferenceEquals(saved.OpponentTeam, restored.OpponentTeam) || saved.OpponentPalette != restored.OpponentPalette ||
                saved.Number != restored.Number || saved.Stage != restored.Stage || saved.InitialScores != restored.InitialScores ||
                bigTeam.ContinuesRemaining != 2 || bigTeam.State != ArcadeCampaignState.Playing)
                throw new Exception($"{size}-fighter Challenger reselect must preserve the suspended Arcade encounter.");
        }
        Console.WriteLine("PASS large Tag and Simul Challenger winners reselect without replacing the suspended encounter");

        var asymmetric = definition.StartSelectedTeam(TeamMode.Tag, [(choices[0], 1), (choices[1], 2)], 783, 1);
        var soloEncounter = asymmetric.Current!;
        if (soloEncounter.OpponentTeam is not null || !asymmetric.CanSuspendTeamForChallenger(TeamMode.Tag))
            throw new Exception("A human Tag pair and solo CPU opponent should preserve the asymmetric encounter.");
        asymmetric.SuspendForTeamChallenger(1, 2, TeamMode.Tag);
        asymmetric.CompleteChallengerBout(1);
        asymmetric.ReselectTeamAfterChallenger(TeamMode.Tag, [(choices[1], 5), (choices[0], 4)]);
        if (asymmetric.Current is not { OpponentTeam: null } returned || returned.Opponent != soloEncounter.Opponent ||
            returned.Number != soloEncounter.Number || returned.Stage != soloEncounter.Stage)
            throw new Exception("Asymmetric reselect must not add a CPU partner or replace the original encounter.");
        Console.WriteLine("PASS asymmetric Tag Challenger keeps the original solo opponent after reselection");

        var soloGuest = definition.StartSelectedTeam(TeamMode.Simul, [(choices[0], 1), (choices[1], 2)], 783, 1);
        var soloOriginal = soloGuest.Current!;
        soloGuest.SuspendForTeamChallenger(1, 2, TeamMode.Simul);
        if (soloGuest.CompleteChallengerBout(2) != 2 ||
            soloGuest.ReselectTeamAfterChallenger(TeamMode.Single, [(choices[1], 6)]) != 2 ||
            soloGuest.Current is not { PlayerTeam: null, OpponentTeam: null } soloResumed ||
            soloResumed.Number != soloOriginal.Number || soloResumed.Stage != soloOriginal.Stage ||
            soloResumed.Opponent != soloOriginal.Opponent || soloGuest.ContinuesRemaining != 1)
            throw new Exception("A solo guest can keep their format after winning without rerolling the CPU encounter.");
        Console.WriteLine("PASS a winning solo Challenger can reselect Single without changing the CPU encounter");

        void ExpectCues(ArcadeEncounter current, string victory)
        {
            var match = Start(startup, current);
            if (match.StageMusic?.FileName != "assigned-stage-row.wav")
                throw new Exception($"An assigned stage path should use the last registered row, got {match.StageMusic?.FileName}.");
            for (int tick = 0; tick < 800 && !match.Complete; tick++)
                match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            if (!match.Complete || match.WinnerTeam != 1 || match.SelectVictoryMusic()?.FileName != victory)
                throw new Exception($"Arcade should play the winning roster row's {victory} cue.");
        }
    }

    private static FightingMatch Start(DesktopStartupPlan startup, ArcadeEncounter encounter)
    {
        var flags = new Dictionary<string, string>
        {
            ["-p1"] = encounter.Player, ["-p2"] = encounter.Opponent, ["-s"] = encounter.Stage,
            ["-time"] = "1", ["-rounds"] = "1",
        };
        var selection = encounter.LoadBattle(startup, flags, new MatchModeContext(encounter.Number, 2) { Name = "arcade" });
        return selection.Definition.Start(783);
    }
}
