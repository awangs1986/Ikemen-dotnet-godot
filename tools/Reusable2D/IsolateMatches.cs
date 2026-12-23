using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

if (args is not [var content, var recording, var proof])
    throw new ArgumentException("Use CONTENT RECORDING PROOF.");

const int restartAt = 80, initialSiblingSeed = 71, restartSeed = 197;
var replay = DiagnosticReplay.Read(recording);
var definition = replay.LoadDefinition(content);
var untouched = definition.Start(replay.Tape.Seed, 0, 0, null, replay.Tape.PreMatchTime);
var sibling = definition.Start(initialSiblingSeed, 0, 3);
var frames = new List<CombatFrame>();
int initialSiblingRng = sibling.RngState;
int rngAtRestart = 0;
int restartInitialRng = 0;

foreach (var input in replay.Tape.Frames)
{
    if (input.Tick == restartAt)
    {
        rngAtRestart = sibling.RngState;
        if (sibling.NextFrame != restartAt || rngAtRestart == initialSiblingRng)
            throw new InvalidOperationException("The sibling must advance gameplay and RNG before restarting.");

        sibling = definition.Start(restartSeed, 0, 3);
        restartInitialRng = sibling.RngState;
        if (sibling.NextFrame != 0 || restartInitialRng != restartSeed || sibling.WinCounts != default)
            throw new InvalidOperationException("The sibling did not restart at its own seed and frame zero.");
    }
    if (!sibling.Complete)
        sibling.Step(new(sibling.NextFrame, InputBits.Left | InputBits.A, InputBits.None));
    frames.Add(untouched.Step(input));
}
if (restartInitialRng == 0 || restartInitialRng == sibling.RngState || sibling.NextFrame <= restartAt)
    throw new InvalidOperationException("The restarted sibling must advance again while the untouched replay finishes.");
if (!untouched.Complete || untouched.WinCounts != new MatchWinCounts(1, 0))
    throw new InvalidOperationException("The untouched Duel replay must finish with the original match winner.");

CombatTrace.Write(Path.Combine(proof, "battle.json"), replay.Tape.Seed, frames);
CombatTrace.WriteDetails(Path.Combine(proof, "events.json"), frames);
CombatTrace.WriteRounds(Path.Combine(proof, "rounds.json"), frames);
File.WriteAllText(Path.Combine(proof, "state.json"), JsonSerializer.Serialize(new
{
    restart_at = restartAt,
    recording_frames = frames.Count,
    sibling_rng = new[] { initialSiblingRng, rngAtRestart, restartInitialRng, sibling.RngState },
    sibling_frames_after_restart = sibling.NextFrame,
    untouched_match_wins = new[] { untouched.WinCounts.Player1, untouched.WinCounts.Player2 },
    untouched_final_rng = untouched.RngState,
}));
