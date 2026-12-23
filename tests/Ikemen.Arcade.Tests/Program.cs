using Ikemen.Core;
using Ikemen.Core.Combat;
using System.Text.Json;

using var fixture = new ContentRoot();
fixture.WriteSelect("""
    [Characters]
    pilot, order = 0
    glider, order = 0, maxmatches = trial
    north, stages/lab.def, includestage = 0, order = 1, ai = 6.5, time = 30, rounds = 1
    dune, order = 1
    bank, order = 2
    harbor, stages/pier.def, stages/mill.def, includestage = 0, order = 2, exclude = 1
    cold, order = 3
    randomselect
    skipslot
    missing
    [ExtraStages]
    stages/hall.def
    stages/loft.def
    stages/dam.def, order = 2
    [Options]
    arcade.maxmatches = 3, 2, 0
    trial.arcade.maxmatches = 0, 0, 1
    """);
var definition = fixture.LoadCampaign();
var run = definition.Start("pilot", 783, remainingContinues: 1);
var first = run.Current!;
Equal(ArcadeCampaignState.Continue, run.RecordResult(playerWon: false), "A loss with credits requests a decision");
Equal(first, run.Current, "Waiting to continue retains the encounter");
try
{
    run.ResolveContinue(accepted: true, selectedPlayer: "harbor");
    throw new Exception("An excluded opponent became a playable character");
}
catch (ArgumentException)
{
    Equal(1, run.ContinuesRemaining, "An invalid reselect does not spend a credit");
}
Equal(ArcadeCampaignState.Playing, run.ResolveContinue(accepted: true, selectedPlayer: "glider"), "Continue returns to battle");
Equal(first with { Player = "chars/glider/glider.def" }, run.Current, "Reselect changes only the player's selected fighter");
Equal(0, run.ContinuesRemaining, "Continue spends a credit after confirmation");
Equal(ArcadeCampaignState.GameOver, run.RecordResult(playerWon: false), "No available credit ends the run");
Equal<ArcadeEncounter?>(null, run.Current, "A finished run has no current fight");
var declined = definition.Start("pilot", 783, remainingContinues: -1);
declined.RecordResult(playerWon: false);
Equal(ArcadeCampaignState.GameOver, declined.ResolveContinue(accepted: false), "Declining ends a run even with unlimited credits");
Equal(-1, declined.ContinuesRemaining, "Unlimited credits are unchanged");
Console.WriteLine("PASS loss, decline, reselect, retry and credit exhaustion");

var carried = definition.Start("pilot", 783, remainingContinues: 1);
Equal(default(MatchWinStreaks), carried.Current!.InitialWinStreaks, "A new run starts without a streak");
Equal(default(MatchScoreTotals), carried.Current!.InitialScores, "A new run starts with zero score");
carried.RecordResult(playerWon: true, new(1, 0), new(201, 37));
Equal(new MatchWinStreaks(1, 0), carried.Current!.InitialWinStreaks, "The next encounter receives the settled streak");
Equal(new MatchScoreTotals(201, 37), carried.Current.InitialScores, "The next encounter starts from recorded scores");
int retryEncounter = carried.Current.Number;
carried.RecordResult(playerWon: false, new(0, 1), new(221, 94));
carried.ResolveContinue(accepted: true);
Equal(retryEncounter, carried.Current!.Number, "Retry keeps the encounter number");
Equal(new MatchWinStreaks(0, 1), carried.Current.InitialWinStreaks, "A retry receives the new streaks");
Equal(new MatchScoreTotals(201, 37), carried.Current.InitialScores, "A retry reads the results before its encounter number");
Console.WriteLine("PASS Arcade carries settled match streaks into the next fight and retries");

var interrupted = definition.Start("pilot", 783, remainingContinues: 2);
var uninterrupted = definition.Start("pilot", 783, remainingContinues: 2);
foreach (var campaign in new[] { interrupted, uninterrupted })
    campaign.RecordResult(true, new(1, 0), new(201, 37));
var retry = interrupted.Current!;
if (!interrupted.CanSuspendForChallenger) throw new Exception("Single Arcade cannot be interrupted");
interrupted.SuspendForChallenger(ownerController: 1, challengerController: 2);
Equal(ArcadeCampaignState.Challenger, interrupted.State, "Challenger suspends rather than settles");
Equal(retry, interrupted.Current, "Suspension retains the exact encounter");
Equal(false, interrupted.CanSuspendForChallenger, "An already suspended challenge cannot be repeated");
ResistInvalid(() => interrupted.RecordResult(true), "Challenger bout must not advance the campaign");
ResistInvalid(() => interrupted.CommitContinue(), "Challenge must not consume a continue");
ResistInvalid(() => interrupted.ReselectAfterChallenger("glider", 4), "Cannot reselect without a challenger winner");
Equal<int?>(2, interrupted.CompleteChallengerBout(winningSide: 2), "The second controller takes over Arcade after winning");
ResistInvalid(() => interrupted.CompleteChallengerBout(winningSide: 1), "Cannot apply the side-match outcome twice");
try
{
    interrupted.ReselectAfterChallenger("harbor", 4);
    throw new InvalidOperationException("Excluded fighter admitted during challenge reselect");
}
catch (ArgumentException)
{
    Equal(retry, interrupted.Current, "Invalid reselect must be atomic");
}
Equal(2, interrupted.ReselectAfterChallenger("glider", 4), "Resume returns the winning physical controller");
Equal(ArcadeCampaignState.Playing, interrupted.State, "Winner reselect resumes the original fight");
Equal(retry with { Player = "chars/glider/glider.def" }, interrupted.Current,
    "The original opponent, palette, stage, and score carry survive the challenge");
Equal(4, interrupted.SelectedPlayerPalette, "The new palette is kept for the resumed fight");
Equal(2, interrupted.ContinuesRemaining, "The challenge spent no continues");
ResistInvalid(() => interrupted.ReselectAfterChallenger("pilot", 1), "Duplicate handoff must not change the resumed player");
foreach (var campaign in new[] { interrupted, uninterrupted })
    campaign.RecordResult(true, new(2, 0), new(370, 41));
Equal(uninterrupted.Current!.Opponent, interrupted.Current!.Opponent, "Challenge does not consume opponent RNG");
Equal(uninterrupted.Current!.Stage, interrupted.Current!.Stage, "Challenge does not consume stage RNG");
Equal(uninterrupted.Current!.OpponentPalette, interrupted.Current!.OpponentPalette, "Challenge does not consume palette RNG");
var abandonedChallenge = definition.Start("pilot", 783, remainingContinues: 2);
abandonedChallenge.SuspendForChallenger(ownerController: 5, challengerController: 2);
Equal<int?>(5, abandonedChallenge.CompleteChallengerBout(1), "The owner keeps Arcade when winning");
abandonedChallenge.AbandonChallenger();
Equal(ArcadeCampaignState.GameOver, abandonedChallenge.State, "Cancel leaves the run, not an unsaved loss");
Equal(2, abandonedChallenge.ContinuesRemaining, "Cancel does not spend credits");
Equal<ArcadeEncounter?>(null, abandonedChallenge.Current, "Cancel discards the suspended encounter");
var drawnChallenge = definition.Start("pilot", 783, remainingContinues: 2);
drawnChallenge.SuspendForChallenger(1, 2);
Equal<int?>(null, drawnChallenge.CompleteChallengerBout(0), "A draw routes to neither controller");
Equal(ArcadeCampaignState.GameOver, drawnChallenge.State, "A drawn challenge leaves Arcade without settling its interrupted match");
Console.WriteLine("PASS Arcade Challenger suspends, reselects and cancels without scoring, continuing or consuming the encounter RNG");

static void ResistInvalid(Action action, string message)
{
    try { action(); }
    catch (InvalidOperationException) { return; }
    throw new Exception(message);
}

var standard = definition.Start("pilot", 783);
var matches = PlayThrough(standard);
Equal(4, matches.Count, "Order limits skip exhausted groups without repeating an opponent");
Equal(4, matches.Select(match => match.Opponent).Distinct().Count(), "All opponents in the finite run are distinct");
Equal(ArcadeCampaignState.Cleared, standard.State, "Winning the last encounter clears Arcade");
Equal("chars/cold/cold.def", definition.Start("glider", 783).Current!.Opponent, "Player-specific match counts take precedence");
var north = matches.Single(match => match.Opponent.Contains("/north/", StringComparison.Ordinal));
Equal("stages/lab.def", north.Stage, "Opponent's assigned stage outranks its order pool");
Equal<float?>(6.5f, north.Ai, "Per-opponent AI is exposed");
Equal<int?>(30, north.Time, "Per-opponent time is exposed");
Equal<int?>(1, north.Rounds, "Per-opponent human-side rounds are exposed");
Equal("stages/dam.def", matches.Single(match => match.Opponent.Contains("/bank/", StringComparison.Ordinal)).Stage,
    "An order-specific stage outranks the common pool");
Equal(true, !definition.SelectableFighters.Contains("chars/harbor/harbor.def"), "Excluded characters remain opponents only");
if (!matches.SequenceEqual(PlayThrough(definition.Start("pilot", 783))))
    throw new Exception("The same seed did not produce the same campaign plan");
Console.WriteLine("PASS finite order limits, per-character profiles, metadata and stage precedence");

fixture.WriteSelect("""
    [Characters]
    pilot, order = 0
    north, order = 0, orderarcade = 1
    dune, order = 0, orderarcade = 1
    cold, order = 1
    [ExtraStages]
    stages/hall.def
    stages/loft.def
    [Options]
    arcade.maxmatches = -1, 5
    """);
var infinite = fixture.LoadCampaign().Start("pilot", 17);
var cycle = new List<ArcadeEncounter>();
for (int index = 0; index < 6; index++)
{
    cycle.Add(infinite.Current!);
    Equal(ArcadeCampaignState.Playing, infinite.RecordResult(playerWon: true), "The -1 order refills the roster");
}
Equal(7, infinite.Current!.Number, "The next roster block preserves match numbering");
foreach (var batch in cycle.Chunk(2))
{
    Equal(2, batch.Select(match => match.Opponent).Distinct().Count(), "Refilled roster draws without replacement");
    Equal(2, batch.Select(match => match.Stage).Distinct().Count(), "Fallback stage shuffling exhausts the pool");
}
Equal(false, cycle.Any(match => match.Opponent.Contains("/cold/", StringComparison.Ordinal)),
    "An Arcade-specific order table replaces the base table");
for (int index = 1; index < cycle.Count; index++)
    if (cycle[index].Stage == cycle[index - 1].Stage)
        throw new Exception("The stage bag repeated the last draw on refill");
Console.WriteLine("PASS Arcade order override, infinite roster generation and stage bag refill");

var crew = new[] { new MatchFighterSource("chars/pilot/pilot.def", 2), new MatchFighterSource("chars/north/north.def", 3) };
foreach (var format in new[] { TeamMode.Simul, TeamMode.Turns, TeamMode.Tag })
{
    var teamRun = definition.StartTeam(format, crew, seed: 783, remainingContinues: 1);
    var started = teamRun.Current!;
    Equal(matches[0].Opponent, started.Opponent, "Team Arcade keeps the standard Arcade opponent pool for a Single CPU side");
    Equal(matches[0].Stage, started.Stage, "Team Arcade uses the same first assigned stage");
    Equal(2, started.PlayerTeam!.Members.Count, "The two human selections go to the live encounter");
    Equal(3, started.PlayerTeam.Members[1].Palette, "A selected partner retains its authored color");
    Equal(format == TeamMode.Simul ? 6.5f : 0, started.PlayerTeam.Members[1].AiLevel, "Only the Simul partner consumes CPU difficulty");
    teamRun.OrderCurrentTeam([1, 0]);
    Equal("chars/north/north.def", teamRun.Current!.Player, "Selecting the second member first changes the battle lead");
    Equal(0f, teamRun.Current.PlayerTeam!.Members[0].AiLevel, "The chosen lead takes the human control slot");
    Equal(format == TeamMode.Simul ? 6.5f : 0, teamRun.Current.PlayerTeam.Members[1].AiLevel,
        "VS order remaps fighters while keeping difficulty attached to the original slot");
    teamRun.RecordResult(false);
    teamRun.ResolveContinue(true);
    Equal(started.Opponent, teamRun.Current!.Opponent, "A retry keeps the CPU");
    Equal(started.Stage, teamRun.Current.Stage, "A retry keeps the stage");
    Equal(started.Player, teamRun.Current.Player, "The next VS screen starts from the original team selection");
    Equal(started.PlayerTeam.Members[0], teamRun.Current.PlayerTeam!.Members[0], "A retry rebuilds the selected lineup");
    teamRun.RecordResult(true);
    Equal(2, teamRun.Current!.Number, "The completed battle advances the Arcade roster");
    Equal(matches[1].Opponent, teamRun.Current.Opponent, "Team Arcade advances the same CPU queue after a win");
}
Console.WriteLine("PASS Team Arcade uses the selected Simul, Turns and Tag formats, original CPU/stage, order and retry");

foreach (var format in new[] { TeamMode.Simul, TeamMode.Turns, TeamMode.Tag })
{
    var againstTeam = definition.StartTeam(TeamMode.Single, [crew[0]], seed: 783,
        remainingContinues: 1, opponentFormat: format, opponentSize: 3);
    var firstLineup = againstTeam.Current!.OpponentTeam!;
    Equal(format, firstLineup.Mode, "The configured CPU mode owns each encounter");
    Equal(3, firstLineup.Members.Count, "A short CPU group fills to the selected team size");
    Equal(2, firstLineup.Members.Select(member => member.DefinitionPath).Distinct().Count(),
        "The short group contributes both available opponent references before repeating one");
    againstTeam.ShuffleCurrentOpponentTeam();
    var ordered = againstTeam.Current!.OpponentTeam!;
    Equal(againstTeam.Current.Opponent, ordered.Members[0].DefinitionPath, "The shuffled CPU lead enters the fight");
    Equal(firstLineup.Members[0].AiLevel, ordered.Members[0].AiLevel, "The CPU lead also retains the slot's AI");
    againstTeam.RecordResult(false);
    againstTeam.ResolveTeamContinue(TeamMode.Turns, crew);
    Equal(TeamMode.Turns, againstTeam.Current!.PlayerTeam!.Mode, "Choosing a different lineup on Continue rebuilds the player side");
    Equal(firstLineup, againstTeam.Current.OpponentTeam, "Retry restores the CPU queue and its original palettes");
}
Console.WriteLine("PASS Team Arcade CPU formats, roster size, shuffle, slot difficulty and continued lineup");

var actual = matches.Select(match => PrintMatch("finite", match))
    .Concat(cycle.Select(match => PrintMatch("repeat", match))).ToArray();
var expected = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "upstream-encounters.tsv"))
    .Where(row => !row.StartsWith('#')).ToArray();
if (!actual.SequenceEqual(expected))
    throw new Exception("Arcade encounter order differs from fixed upstream:\n" + string.Join('\n', actual));
Console.WriteLine($"PASS {actual.Length} seeded opponent/stage rows match fixed upstream");

fixture.WriteSelect("""
    [Characters]
    pilot, order = 0
    glider
    north
    dune
    bank
    harbor
    cold
    [ExtraStages]
    stages/hall.def
    [Options]
    arcade.maxmatches = 6
    """);
var expectedLevels = new float?[] { 5, 5, 5, 5, 6, 7 };
var adjusted = PlayThrough(fixture.LoadCampaign().Start("pilot", 783));
if (!adjusted.Select(match => match.Ai).SequenceEqual(expectedLevels))
    throw new Exception("Arcade AI ramp does not match fixed start.f_aiRamp: " +
                        string.Join(", ", adjusted.Select(match => match.Ai)));
fixture.DisableDifficultyRamp();
if (PlayThrough(fixture.LoadCampaign().Start("pilot", 783)).Any(match => match.Ai != 5))
    throw new Exception("AI.Ramping = false should use the configured difficulty for every encounter");
Console.WriteLine("PASS fixed-upstream six-match difficulty ramp and explicit off switch");
var repeatedLevels = cycle.Append(infinite.Current!).Select(match => match.Ai);
if (!repeatedLevels.SequenceEqual(new float?[] { 5, 5, 5, 5, 5, 6, 7 }))
    throw new Exception("Difficulty scheduling diverges when the reference roster appends new blocks");
Console.WriteLine("PASS fixed-upstream ramp across two infinite roster refill boundaries");

// Fixed start.f_selectPal with seed 783, after the two draws for a one-entry roster.
foreach (var (name, random, mirror, selected, available, expectedPalette) in new[]
{
    ("authored-default", false, false, 1, 3, 2),
    ("randomizable", true, false, 1, 3, 3),
    ("mirror-default", false, true, 2, 3, 3),
    ("mirror-random", true, true, 1, 3, 3),
    ("mirror-index-length", true, true, 3, 3, 2),
    ("mirror-one", false, true, 1, 1, 1),
})
{
    fixture.WritePaletteScenario(random, mirror, available);
    var paletteRun = fixture.LoadCampaign().Start("pilot", 783, remainingContinues: 1, playerPalette: selected);
    var encounter = paletteRun.Current!;
    Equal(expectedPalette, encounter.OpponentPalette, name);
    Equal(ArcadeCampaignState.Continue, paletteRun.RecordResult(playerWon: false), $"{name} continue");
    paletteRun.ResolveContinue(accepted: true);
    Equal(encounter, paletteRun.Current, $"{name} retry retains the original opponent palette");
}
Console.WriteLine("PASS six fixed-upstream Arcade opponent palettes and retained palettes on continue");

fixture.WriteSelect("""
    [Characters]
    pilot, order = 0
    glider, order = 0, maxmatches = trial
    north, orderarcade = 1, ordertimeattack = 2
    dune, ordertimeattack = 1
    [ExtraStages]
    stages/hall.def
    [Options]
    arcade.maxmatches = 1, 0
    timeattack.maxmatches = 0, 1
    trial.timeattack.maxmatches = 1, 0
    """);
var timeAttack = fixture.LoadCampaign(timeAttack: true);
var timed = timeAttack.Start("pilot", 783, remainingContinues: 1);
Equal("chars/north/north.def", timed.Current!.Opponent, "Time Attack uses its own order and counts");
Equal(true, timed.IsLastEncounter, "Time Attack's only encounter is final");
timed.RecordResult(false);
Equal(ArcadeCampaignState.Playing, timed.ResolveContinue(true), "A credit retries the final encounter");
Equal("chars/north/north.def", timed.Current!.Opponent, "Retry retains the encounter's opponent");
Equal("chars/dune/dune.def", timeAttack.Start("glider", 783).Current!.Opponent,
    "The Time Attack character profile overrides the global roster limit");
Equal("chars/north/north.def", fixture.LoadCampaign().Start("pilot", 783).Current!.Opponent,
    "Existing Arcade order still works");
Console.WriteLine("PASS Time Attack uses its mode-specific opponent table, profile and final encounter");

var freshStats = fixture.CreateStats();
var freshRun = new TimeAttackRun(freshStats);
freshRun.RecordMatch(1, 120, 0, 25000);
var freshPlacement = freshRun.Finish(cleared: true, "chars/kfm_zss/kfm_zss.def", difficulty: 5);
Equal(1, freshPlacement.Place, "A clean installation records its first ranked clear");
var statsPath = Path.Combine(freshStats.ContentRoot, freshStats.StatsPath);
using (var saved = JsonDocument.Parse(File.ReadAllText(statsPath)))
    Equal(1, saved.RootElement.GetProperty("modes").GetProperty("timeattack").GetProperty("clear").GetInt32(),
        "The first clear is written to the original stats path");
Console.WriteLine("PASS Time Attack saves its first clear on a clean installation");

var stats = fixture.CreateStats("""{"custom":{"keep":true}}""");
var completed = new TimeAttackRun(stats);
completed.RecordMatch(1, 120, 0, 25000);
Equal(true, completed.WouldRank(cleared: true), "A clear with an empty table qualifies");
var rank = completed.Finish(cleared: true, "chars/kfm_zss/kfm_zss.def", difficulty: 5);
Equal(1, rank.Place, "The original two-second clear occupies the first row");
completed.SaveName(rank.Place, "AAA");
var tied = new TimeAttackRun(stats);
tied.RecordMatch(1, 120, 0, 25000);
Equal(2, tied.Finish(true, "chars/kfm_zss/kfm_zss.def", 5).Place, "Equal times keep the previous row first");
var loss = new TimeAttackRun(stats);
loss.RecordMatch(2, 120, 0, 0);
Equal(0, loss.Finish(false, "chars/kfm_zss/kfm_zss.def", 5).Place, "Losing updates time without qualifying");
using (var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(stats.ContentRoot, stats.StatsPath))))
{
    var root = saved.RootElement;
    var mode = root.GetProperty("modes").GetProperty("timeattack");
    Equal(6d, root.GetProperty("playtime").GetDouble(), "All three plays count toward playtime");
    Equal(2, mode.GetProperty("clearcount").GetProperty("kfm_zss").GetInt32(), "Two clears for the selected character");
    var existing = mode.GetProperty("ranking")[0];
    Equal("AAA", existing.GetProperty("name").GetString(), "Initials survive tied and losing runs");
    Equal(2d, existing.GetProperty("time").GetDouble(), "Time uses the public original seconds format");
    Equal(25000, existing.GetProperty("score").GetInt32(), "Score derives from the settled match");
    Equal(true, root.GetProperty("custom").GetProperty("keep").GetBoolean(), "Existing stats keys remain intact");
}
Console.WriteLine("PASS original Time Attack seconds, stable tie order, initials, and failed-run persistence");

var teamStats = new CampaignRunStatistics(stats, "arcade", "score");
teamStats.RecordMatch(1, 180, 0, 50000);
var teamRank = teamStats.Finish(true, [crew[1].DefinitionPath, crew[0].DefinitionPath], TeamMode.Simul, difficulty: 5);
Equal("north,pilot", string.Join(',', teamRank.Ranking[0].Characters), "Ranked characters follow the live battle's VS order");
Equal((int)TeamMode.Simul, teamRank.Ranking[0].TeamMode, "The ranked record stores its real team mode");
using (var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(stats.ContentRoot, stats.StatsPath))))
{
    var arcade = saved.RootElement.GetProperty("modes").GetProperty("arcade");
    Equal(1, arcade.GetProperty("clearcount").GetProperty("north").GetInt32(), "The loaded lead receives the clear");
    Equal(2, arcade.GetProperty("ranking")[0].GetProperty("chars").GetArrayLength(), "Both team members are saved");
}
Console.WriteLine("PASS Team Arcade records the ordered characters, mode and lead clear count");

using (var legacyRoot = new ContentRoot())
{
    var legacy = legacyRoot.CreateStats("""
        {"playtime":"2.5","modes":{"arcade":{"playtime":"1.25","clear":"4","clearcount":{"kfm":"3"},
            "ranking":[{"score":"400","win":true,"name":321,"chars":[]},{"time":"3.75","chars":[2,"kfm"]},null]}}}
        """);
    var ranked = new CampaignRunStatistics(legacy, "arcade", "score");
    ranked.RecordMatch(1, 120, 0, 300);
    Equal(true, ranked.WouldRank(true), "Incomplete rows do not prevent a new ranking");
    var placed = ranked.Finish(true, "chars/kfm/KFM.def", 7);
    var published = CampaignRunStatistics.ReadPublishedRanking(legacy, "arcade")!;
    Equal(0, published[0].Characters.Count, "Empty selection is safe to enumerate");
    Equal(0, published[3].Characters.Count, "Missing selection is safe to enumerate");
    Equal(0, placed.Ranking[3].Characters.Count, "Finish returns an empty list for a nil wire value");
    Equal(2, placed.Place, "Numeric old score sorts before the new row");
    var path = Path.Combine(legacy.ContentRoot, legacy.StatsPath);
    using var after = JsonDocument.Parse(File.ReadAllText(path));
    var data = after.RootElement;
    var mode = data.GetProperty("modes").GetProperty("arcade");
    var rows = mode.GetProperty("ranking");
    Equal(4.5d, data.GetProperty("playtime").GetDouble(), "Legacy quoted playtime");
    Equal(3.25d, mode.GetProperty("playtime").GetDouble(), "Mode playtime");
    Equal(5, mode.GetProperty("clear").GetInt32(), "Clear total");
    Equal(4, mode.GetProperty("clearcount").GetProperty("kfm").GetInt32(), "Leader clear count");
    Equal(4, rows.GetArrayLength(), "A sparse entry keeps its place");
    Equal("", rows[0].GetProperty("name").GetString(), "A non-string name is empty");
    Equal(JsonValueKind.Null, rows[0].GetProperty("chars").ValueKind, "Empty characters have nil wire form");
    Equal(1, rows[0].GetProperty("win").GetInt32(), "Boolean flag reads as one");
    Equal(3.75d, rows[2].GetProperty("time").GetDouble(), "Quoted time");
    Equal("", rows[2].GetProperty("chars")[0].GetString(), "Invalid character entry becomes empty");
    Equal(0, rows[3].GetProperty("score").GetInt32(), "Missing score defaults to zero");
    var oldLoss = legacyRoot.CreateStats("""{"modes":{"timeattack":{"clear":"8","ranking":{}}}}""");
    var failed = new TimeAttackRun(oldLoss);
    failed.RecordMatch(2, 15, 1, 0);
    Equal(0, failed.Finish(false, "chars/kfm/kfm.def", 5).Place, "An unranked loss stays unranked");
    using var savedLoss = JsonDocument.Parse(File.ReadAllText(path));
    var lost = savedLoss.RootElement.GetProperty("modes").GetProperty("timeattack");
    Equal("8", lost.GetProperty("clear").GetString(), "Loss does not rewrite existing clear data");
    Equal(JsonValueKind.Object, lost.GetProperty("ranking").ValueKind, "Loss leaves the old table untouched");
}
Console.WriteLine("PASS Sparse rankings and legacy counters round-trip across a clear and loss");

using (var overflowRoot = new ContentRoot())
{
    foreach (string value in new[] { "9223372036854775807", "9223372036854775808", "-9223372036854775809",
        "1e1000", "-1e1000", "1e50", "-1e50", "\"9223372036854775808\"" })
    {
        var oversized = overflowRoot.CreateStats("{\"modes\":{\"arcade\":{\"clear\":" + value + "}}}");
        var originalFile = Path.Combine(oversized.ContentRoot, oversized.StatsPath);
        var originalBytes = File.ReadAllBytes(originalFile);
        var result = new CampaignRunStatistics(oversized, "arcade", "score");
        result.RecordMatch(1, 61, 0, 35);
        bool refused = false;
        try { result.Finish(true, "chars/kfm/kfm.def", 4); }
        catch (JsonException) { refused = true; }
        Equal(true, refused && originalBytes.SequenceEqual(File.ReadAllBytes(originalFile)), $"Oversized counter {value} is not overwritten");
    }
}
Console.WriteLine("PASS Out-of-range counters are rejected without altering legacy files");

using (var dottedRoot = new ContentRoot())
{
    var setup = dottedRoot.CreateStats("""{"modes":{"arcade":{"clearcount":{"kfm.rev2":6,"kfm":{"rev2":5}}}}}""");
    var dotted = new CampaignRunStatistics(setup, "arcade", "score");
    dotted.RecordMatch(1, 70, 0, 19);
    dotted.Finish(true, "chars/variant/KFM.rev2.def", 1);
    var file = Path.Combine(setup.ContentRoot, setup.StatsPath);
    using var savedDotted = JsonDocument.Parse(File.ReadAllText(file));
    var arcade = savedDotted.RootElement.GetProperty("modes").GetProperty("arcade");
    Equal(6, arcade.GetProperty("clearcount").GetProperty("kfm").GetProperty("rev2").GetInt32(), "Dotted clear-count path");
    Equal(6, arcade.GetProperty("clearcount").GetProperty("kfm.rev2").GetInt32(), "Unrelated literal key retained");
    Equal("kfm.rev2", arcade.GetProperty("ranking")[0].GetProperty("chars")[0].GetString(), "Ranking keeps the dotted stem");
    var numbered = new CampaignRunStatistics(setup, "arcade", "score");
    numbered.RecordMatch(1, 70, 0, 20);
    numbered.Finish(true, "chars/variant/Pilot.2.rev.def", 1);
    using var savedNumbers = JsonDocument.Parse(File.ReadAllText(file));
    var counts = savedNumbers.RootElement.GetProperty("modes").GetProperty("arcade").GetProperty("clearcount").GetProperty("pilot");
    Equal(3, counts.GetArrayLength(), "Numeric path segment creates a sparse array");
    Equal(JsonValueKind.Null, counts[1].ValueKind, "No synthesized wins");
    Equal(1, counts[2].GetProperty("rev").GetInt32(), "Nested win belongs to the right index");
    var before = File.ReadAllText(file);
    var huge = new CampaignRunStatistics(setup, "arcade", "score");
    huge.RecordMatch(1, 90, 0, 11);
    bool refused = false;
    try { huge.Finish(true, "chars/variant/XL.2147483647.def", 1); }
    catch (JsonException) { refused = true; }
    Equal(true, refused && File.ReadAllText(file) == before, "Extreme index never expands or replaces the save");
}
Console.WriteLine("PASS Dotted and numeric leader paths preserve unrelated clear counters");

using (var appendRoot = new ContentRoot())
{
    var setup = appendRoot.CreateStats("""{"modes":{"arcade":{"clearcount":{"kfm":[{"alt":5}]}}}}""");
    foreach (string stem in new[] { "KFM..alt", "KFM.-1.alt", "KFM.0.alt" })
    {
        var campaignStats = new CampaignRunStatistics(setup, "arcade", "score");
        campaignStats.RecordMatch(1, 60, 0, 100);
        campaignStats.Finish(true, "chars/variant/" + stem + ".def", 5);
    }
    using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(setup.ContentRoot, setup.StatsPath)));
    var nodes = saved.RootElement.GetProperty("modes").GetProperty("arcade").GetProperty("clearcount").GetProperty("kfm");
    Equal(3, nodes.GetArrayLength(), "Empty and -1 array segments append rather than overwriting player zero");
    Equal(6, nodes[0].GetProperty("alt").GetInt32(), "Only the explicit index increments the original count");
    Equal(1, nodes[1].GetProperty("alt").GetInt32(), "First appended clear");
    Equal(1, nodes[2].GetProperty("alt").GetInt32(), "Second appended clear");
}
Console.WriteLine("PASS Continuing a dotted legacy selection does not overwrite the first character");

using (var wideRoot = new ContentRoot())
{
    var setup = wideRoot.CreateStats("""
        {"modes":{"arcade":{"ranking":[
          {"score":3800000000,"win":4294967295,"name":"ONE","chars":["pilot"]},
          {"score":"3800000000","name":"TWO","lose":4294967296,"consecutive":2147483648},
          {"score":-3800000000,"name":"LOW"}]}}}
        """);
    var file = Path.Combine(setup.ContentRoot, setup.StatsPath);
    var original = File.ReadAllBytes(file);
    var scoreRun = new CampaignRunStatistics(setup, "arcade", "score");
    scoreRun.RecordMatch(1, 120, 0, 300);
    Equal(300, scoreRun.Score, "Live score stays Int32");
    Equal(true, scoreRun.WouldRank(true), "A campaign can compare itself with old scores");
    var table = CampaignRunStatistics.ReadPublishedTable(setup, "arcade")!;
    Equal(3800000000L, table[0].Score, "Wide score from a JSON number");
    Equal(3800000000L, table[1].Score, "Wide score from a numeric string");
    var display = new ScreenpackTimeAttackRanking(setup, "arcade", "score");
    Equal("3800000000", display.FormatPublishedResult(table[0].Time, table[0].Score, table[0].Win), "No display narrowing");

    int refusals = 0;
    try { CampaignRunStatistics.ReadPublishedRanking(setup, "arcade"); } catch (JsonException) { refusals++; }
    try { scoreRun.Finish(true, "chars/pilot/pilot.def", 4); } catch (JsonException) { refusals++; }
    Equal(2, refusals, "Legacy callers never receive wrapped scores");
    Equal(true, File.ReadAllBytes(file).SequenceEqual(original), "Legacy refusal is non-mutating");

    var result = scoreRun.FinishPublished(true, "chars/pilot/pilot.def", 4);
    Equal(3, result.Place, "A new score ranks between a positive tie and the negative tail");
    scoreRun.SaveName(result.Place, "AAA");
    var saved = CampaignRunStatistics.ReadPublishedTable(setup, "arcade")!;
    Equal("ONE,TWO,AAA,LOW", string.Join(",", saved.Select(row => row.Name)), "Stable ties and exact name index");
    Equal(4294967295L, saved[0].Win, "Legacy win count");
    Equal(4294967296L, saved[1].Lose, "Legacy loss count");
    Equal(2147483648L, saved[1].Consecutive, "Legacy streak");
    Equal(-3800000000L, saved[3].Score, "Negative tail remains negative");
    var once = File.ReadAllBytes(file);
    bool refused = false;
    try { scoreRun.FinishPublished(true, "chars/pilot/pilot.def", 4); } catch (InvalidOperationException) { refused = true; }
    Equal(true, refused && File.ReadAllBytes(file).SequenceEqual(once), "Wide projection still settles exactly once");
}
Console.WriteLine("PASS published scores retain wide old values and ties without widening live or legacy score APIs");

using (var signRoot = new ContentRoot())
{
    var setup = signRoot.CreateStats();
    var layout = new ScreenpackTimeAttackRanking(setup, "arcade", "score");
    Equal("-0000007", layout.FormatResult(0, -7, 0), "Zeroes follow a negative score sign");
    Equal("-9223372036854775808", layout.FormatPublishedResult(0, long.MinValue, 0), "MinValue needs no negation");
    Equal("00000000", layout.FormatResult(0, 0, 0), "Zero still pads");
    Equal("00000400", layout.FormatResult(0, 400, 0), "Positive still pads");
}
Console.WriteLine("PASS zero-padded ranking numbers keep their sign in front");

static string PrintMatch(string kind, ArcadeEncounter match) =>
    $"{kind}\t{match.Number}\t{match.Opponent}\t{match.Stage}";

static List<ArcadeEncounter> PlayThrough(ArcadeCampaign campaign)
{
    var encounters = new List<ArcadeEncounter>();
    while (campaign.Current is { } encounter)
    {
        encounters.Add(encounter);
        campaign.RecordResult(playerWon: true);
    }
    return encounters;
}

static void Equal<T>(T expected, T actual, string name)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{name}: expected '{expected}', got '{actual}'");
}

internal sealed class ContentRoot : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("ikemen-arcade-");

    public ContentRoot()
    {
        Write("data/theme.def", "[Info]\nname = Hangar\n[Files]\nselect = select.def\n");
        Write("boot.ini", "[Config]\nMotif = data/theme.def\nSystem = native-hangar\n");
        foreach (string fighter in new[] { "pilot", "glider", "north", "dune", "bank", "harbor", "cold" })
            Write($"chars/{fighter}/{fighter}.def", $"[Info]\nname = {fighter}\n");
        foreach (string stage in new[] { "lab", "pier", "mill", "hall", "loft", "dam" })
            Write($"stages/{stage}.def", $"[Info]\nname = {stage}\n");
    }

    public void WriteSelect(string text) => Write("data/select.def", text);

    public void DisableDifficultyRamp() => File.AppendAllText(Path.Combine(directory.FullName, "boot.ini"),
        "\n[Arcade]\nAI.Ramping = false\n");

    public void WritePaletteScenario(bool random, bool mirror, int palettes)
    {
        Write("boot.ini", "[Config]\nMotif = data/theme.def\nSystem = native-hangar\n" +
            $"[Arcade]\nAI.RandomColor = {(random ? 1 : 0)}\n");
        string opponent = mirror ? "pilot" : "north";
        string players = mirror ? "pilot, order = 1" : "pilot, order = 0\nnorth, order = 1";
        WriteSelect($"[Characters]\n{players}\n[ExtraStages]\nstages/hall.def\n[Options]\narcade.maxmatches = 1\n");
        string slots = string.Join('\n', Enumerable.Range(1, palettes).Select(number => $"pal{number} = palette-{number}.act"));
        Write($"chars/{opponent}/{opponent}.def", $"[Info]\nname = {opponent}\npal.defaults = 2, 3\n[Files]\n{slots}\n");
    }

    public ArcadeCampaignDefinition LoadCampaign(bool timeAttack = false)
    {
        var modes = new DesktopGameModes<ArcadeCampaignDefinition>();
        modes.Register("native-hangar", plan => timeAttack
            ? ArcadeCampaignDefinition.ForTimeAttack(SelectRoster.Load(plan), plan.Configuration, path => SelectPortraits.Load(plan, path))
            : ArcadeCampaignDefinition.Load(plan));
        return modes.Open(directory.FullName, ["-config", "boot.ini"], persist: false);
    }

    public DesktopStartupPlan CreateStats(string? stats = null)
    {
        if (stats is not null) Write("save/stats.json", stats);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("native-hangar", plan => plan);
        return modes.Open(directory.FullName, ["-config", "boot.ini"], persist: false);
    }

    private void Write(string name, string text)
    {
        string path = Path.Combine(directory.FullName, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Dispose() => directory.Delete(recursive: true);
}
