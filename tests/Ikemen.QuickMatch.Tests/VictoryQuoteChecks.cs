using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class VictoryQuoteChecks
{
    internal static void Run(string game, string fighter)
    {
        string constants = Path.Combine(game, Path.GetDirectoryName(fighter)!, "body.cns");
        string original = File.ReadAllText(constants);
        try
        {
            File.AppendAllText(constants, """


                [Quotes]
                victory17 = "Q17 BASE QUOTE"
                victory73 = "Q73 CLEARED"

                [en.Quotes]
                victory73 = ""
                victory82 = "Q82 LOCALIZED"

                [Statedef -2]
                [State -2, Fix the winning side at timeout]
                type = LifeSet
                trigger1 = PlayerNo = 2 && RoundState = 2
                value = 35

                [State -2, Set both fighters' quote indices]
                type = VictoryQuote
                trigger1 = RoundState = 2
                value = ifelse(PlayerNo = 1, 17, 82)
                """);
            var definition = Load(game, fighter);
            CheckDecisiveStageMusic(game, fighter);
            string output = Path.Combine(game, "victory-quote.log");
            var log = new QuickMatchLog(definition, 0, 0, 1, 2);
            var match = Finish(definition, 783, log);
            log.Write(output);
            var indices = File.ReadLines(output).Select(line => line.TrimStart())
                .Where(line => line.StartsWith("[\"WinQuote\"]", StringComparison.Ordinal)).ToArray();
            if (indices is not ["[\"WinQuote\"] => 17", "[\"WinQuote\"] => 82"])
                throw new Exception($"The round must record both fighters' authored quote indices. Got {string.Join(", ", indices)}.");
            Console.WriteLine("PASS the public settlement reports both fighters' scripted victory quote indices");

            int seed = match.RngState;
            string quote = match.SelectVictoryQuote("FALLBACK");
            if (quote != "Q17 BASE QUOTE" || match.RngState != seed)
                throw new Exception($"The explicit base quote must survive the sparse language overlay without a draw. Got '{quote}'.");

            string fixture = File.ReadAllText(constants);
            File.WriteAllText(constants, fixture.Replace("PlayerNo = 1, 17, 82", "PlayerNo = 1, 73, 82"));
            var explicitEmpty = Finish(Load(game, fighter), 783);
            if (explicitEmpty.SelectVictoryQuote("FALLBACK") != "" || explicitEmpty.RngState != seed)
                throw new Exception("The locale's explicit empty quote must display blank without a draw.");

            File.WriteAllText(constants, fixture.Replace("PlayerNo = 1, 17, 82", "PlayerNo = 1, -1, 82"));
            var random = Load(game, fighter);
            foreach (int initial in new[] { 783, 65536 })
            {
                var settlement = Finish(random, initial);
                int next = (int)((long)settlement.RngState * 16807 % int.MaxValue);
                string expected = next <= int.MaxValue / 2 ? "Q17 BASE QUOTE" : "Q82 LOCALIZED";
                quote = settlement.SelectVictoryQuote("FALLBACK");
                if (quote != expected || settlement.RngState != next)
                    throw new Exception($"The random quote must select from the two non-empty slots with one draw. Got '{quote}'.");
            }

            File.WriteAllText(constants, File.ReadAllText(constants).Replace("Q17 BASE QUOTE", "").Replace("Q82 LOCALIZED", ""));
            var noQuotes = Finish(Load(game, fighter), 783);
            if (noQuotes.SelectVictoryQuote("FALLBACK") != "FALLBACK" || noQuotes.RngState != seed)
                throw new Exception("An empty quote list must display the motif fallback without a draw.");
            Console.WriteLine("PASS victory quotes preserve sparse locale overrides, empty explicit slots and random draw order");
        }
        finally
        {
            File.WriteAllText(constants, original);
        }
    }

    private static MatchDefinition Load(string game, string fighter) =>
        MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini", roundTimeTicks: 60, matchWins: 1, maxDraws: 0);

    private static void CheckDecisiveStageMusic(string game, string fighter)
    {
        File.WriteAllBytes(Path.Combine(game, "stages/victory-check.mp3"), []);
        string baseStage = File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"));
        int present = Play("victory-check.mp3", exists: true);
        int missing = Play("missing-victory-check.mp3", exists: false);
        if (present != missing)
            throw new Exception("A missing stage track must consume exactly the same draws as a track that can be opened.");
        Console.WriteLine("PASS decisive stage victory music consumes one draw and survives settlement, including a missing file");

        int Play(string file, bool exists)
        {
            string stage = $"stages/{Path.GetFileNameWithoutExtension(file)}.def";
            File.WriteAllText(Path.Combine(game, stage), baseStage + $"\n[Music]\nvictory.bgm = {file}\n");
            var definition = MatchDefinition.Load(game, fighter, fighter, stage, "reference/fight.def",
                "reference/config.ini", roundTimeTicks: 60, matchWins: 2, maxDraws: 0);
            var match = definition.Start(783);
            while (!match.Complete)
            {
                var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                bool choseVictory = match.StageMusic?.FileName == file;
                if (choseVictory != (frame.Round.Number == 2 && frame.Round.Winner == 0))
                    throw new Exception($"Stage victory music picked on the wrong tick of round {frame.Round.Number}.");
            }
            int seed = match.RngState;
            var track = match.SelectVictoryMusic();
            if (track?.FileName != file || (track.Path is not null) != exists || match.RngState != seed)
                throw new Exception("The stage track must carry through the settlement without another draw.");
            return seed;
        }
    }

    private static FightingMatch Finish(MatchDefinition definition, int seed, QuickMatchLog? log = null)
    {
        var match = definition.Start(seed);
        while (!match.Complete)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            log?.Observe(frame);
        }
        if (match.WinnerTeam != 1)
            throw new Exception("The quote fixture must end with a P1 timeout win.");
        return match;
    }
}
