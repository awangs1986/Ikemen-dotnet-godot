using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

if (args.Length != 3) throw new ArgumentException("content, output, scenario");
var label = args[2];
var reset = label is "reset" or "reset-exit" or "keep-bg";
var simul = label is "simul" or "simul-detached";
var setup = new MatchSetup("chars/kfm/sound-probe.def", "chars/kfm/kfm.def",
    "stages/interactivestage.def", "data/fight.def", "save/config.ini", reset ? 100 : 5940)
{
    Motif = "data/ikemen1/system.def",
    MatchWins = reset ? 2 : 1
};
// The original first-frame Simul check covers RNG, elapsed time and score.
// It does not yet include fighter names. Use unmodified stock players in all four slots.
if (simul)
{
    setup = setup with
    {
        Player1 = setup.Player2,
        RoundTimeTicks = 240,
        Player1SimulPartners = [new(setup.Player2, 3)],
        Player2SimulPartners = [new(setup.Player2, 4)]
    };
}

var definition = setup.Load(args[0]);
var fight = simul
    ? definition.StartRollback(2068038763, preMatchTime: 0, connectionTime: 4434)
    : definition.StartRollback(1729, preMatchTime: 2, connectionTime: 0);
var actual = new RollbackMatch(fight, 60);
var data = new List<object>();
var saved = new Dictionary<int, RollbackMatch>();
var cuts = new HashSet<int> { 0, 1, 98, 207, 267, 268, 269, 270, 281, 306 };
int limit = reset ? 1100 : simul ? 238 : 380;
for (int i = 0; i <= limit && !actual.Match.Complete; i++)
{
    if (cuts.Contains(i) || (reset && i >= 400 && i % 90 == 0)) saved[i] = actual.Fork();
    data.Add(Observe(actual, i));
}

var checks = new List<object>();
foreach (var (cut, snapshot) in saved)
{
    int last = Math.Min(cut + 110, data.Count - 1);
    var fork = snapshot.Fork();
    for (int i = cut; i <= last; i++)
    {
        var seen = JsonSerializer.Serialize(Observe(fork, i));
        var expected = JsonSerializer.Serialize(data[i]);
        if (seen != expected)
            throw new Exception($"Restore {cut} diverged at {i}: {seen[..160]}");
    }
    checks.Add(new { cut, last });
}

var packet = new
{
    label,
    core = Digest(typeof(FightingMatch).Assembly.Location),
    attachments = definition.StageAttachments.Select(a => new
    {
        a.Slot, a.Source.DefinitionPath, error = a.CompileDiagnostic?.ToString()
    }),
    slots = definition.ActiveStageSlots,
    data,
    checks
};
File.WriteAllBytes(args[1], JsonSerializer.SerializeToUtf8Bytes(packet));
Console.WriteLine($"{label}: {data.Count} live frames, {checks.Count} independent forks.");

static string Digest(string name) =>
    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(name))).ToLowerInvariant();

static object Observe(RollbackMatch match, int i)
{
    var packet = match.Advance(new TwoPlayerInputFrame(i, InputBits.None, InputBits.None));
    var f = packet.Combat ?? throw new Exception("Unexpected nonlogic pass.");
    var stage = match.Match.Stage;
    return new
    {
        frame = i, f.ScriptGameTime, f.Time, f.Tick, f.RoundState, f.RngState, packet.Checksum,
        stateTime = match.Match.ReadMatchTime(false), f.Round.Number, f.Round.Over, f.Round.MatchOver,
        checksumRoots = Enumerable.Range(1, 12).Select(slot => f.FindPlayer(slot)).OfType<FighterFrame>()
            .Select(x => new
            {
                x.Slot, x.Life, x.Hit.RedLife, x.Hit.DizzyPoints, x.Hit.GuardPoints,
                x.Hit.Power, x.Action, x.ScoreTotal
            }),
        f.Combos,
        slots = f.StageActors?.Select(x => new { x.Slot, x.State, x.Action, x.Life, x.StateTime }),
        players = new[] { f.Player1, f.Player2 }.Select(x => new
        {
            x.Slot, x.State, x.Action, x.Life, x.StateTime, x.Position
        }),
        helpers = f.Helpers?.Select(h => new
        {
            h.Id, h.ParentId, h.HelperId, h.Fighter.State, h.Fighter.Action, h.Fighter.Position
        }),
        pillars = new
        {
            stage.CameraLeft, stage.CameraRight, f.ViewLeft, f.ViewRight, f.CameraScale, f.CameraY
        },
        layers = f.StageBackgroundLayers?.Select(e => new
        {
            key = e.Key, e.Value.ActionNumber, e.Value.AnimationTicks
        }),
        f.StageAnimationTicks,
        f.StageTick,
        particles = f.Explods.Count(e => e.OwnerSlot == 9 && e.Id == 600),
        sounds = f.SoundEvents.Select(s => new { s.Tick, s.Ordinal, s.Slot, s.Group, s.Number, s.Stopped }),
        contacts = f.Contacts.Count
    };
}
