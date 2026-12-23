using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
if (args.Length != 4 || Sha(typeof(MatchDefinition).Assembly.Location) != args[3] ||
    Sha(args[0]) != "68bd9d69d1773b642754819c82e01e805112d66e8fa4d5d487d5697ef7eb1c32")
    throw new InvalidDataException("Expected the pinned duel archive and managed engine");
string game = Path.GetFullPath(args[1]);
if (Directory.Exists(game)) throw new IOException("Requires a fresh directory");
ZipFile.ExtractToDirectory(args[0], game);
string[] cases = ["legacy", "ikemen", "no-auto", "no-face", "no-stage", "neutral", "front"];
var results = new List<object>();
var issues = new List<string>();
foreach (string key in cases)
{
    string hero = $"chars/hit-confirm/{key}.def";
    string stage = $"stages/{key}.def";
    string script = $"chars/hit-confirm/{key}.zss";
    string def = File.ReadAllText(Path.Combine(game, "chars/hit-confirm/robot.def"))
        .Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {key}.zss");
    if (key == "ikemen") def = def.Replace("[Info]", "[Info]\nikemenversion = 1.0");
    File.WriteAllText(Path.Combine(game, hero),def);
    string arena = File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"));
    if (key == "no-stage") arena = arena.Replace("autoturn = 1","autoturn = 0");
    File.WriteAllText(Path.Combine(game, stage),arena);
    string flag = key switch {
        "no-auto" => "AssertSpecial { flag: NoAutoTurn; }",
        "no-face" => "AssertSpecial { flag: NoFaceP2; }",
        _ => ""
    };
    string enemy = key == "front" ? "PosSet { x: 0; }" : "PosSet { x: -91; }";
    File.WriteAllText(Path.Combine(game, script),$$"""
        [Statedef -4]
        if GameTime = 6 {
            if TeamSide = 1 { ChangeState { value: 8840; ctrl: 0; } }
            else { ChangeState { value: 8850; ctrl: 0; } }
        }
        [Statedef 8840; type: C; movetype: A; physics: N; anim: 0; ctrl: 0;]
        if GameTime = 8 { ChangeState { value: 8811; ctrl: 1; } }
        [Statedef 8811; type: S; movetype: I; physics: N; anim: 0; ctrl: 1;]
        {{flag}}
        [Statedef 8850; type: S; movetype: A; physics: N; anim: 0; ctrl: 0;]
        {{enemy}}
        AttackDist { width: 300,300; }
        """);
    var definition = MatchDefinition.Load(game, hero, hero, stage, "reference/fight.def", "reference/config.ini", matchWins:1);
    var match = definition.Start(783);
    CombatFrame? before = null;
    while (match.GameTime < 8 && match.NextFrame < 12)
        before = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
    if (before is null || match.GameTime != 8) throw new InvalidDataException("No GT8 boundary");
    var restored = match.CaptureSnapshot().Restore();
    TwoPlayerInputFrame input = new(match.NextFrame, key == "neutral" ? InputBits.None : InputBits.Left, InputBits.None);
    var after = match.Step(input);
    var replay = restored.Step(input);
    var a = before.Player1;
    var b = after.Player1;
    var want = key == "legacy" ? -1 : 1;
    bool ok = a.State == 8840 && a.Facing == 1 && a.Hit.InGuardDistance &&
        (key == "front" ? a.Position.X < before.Player2.Position.X : a.Position.X > before.Player2.Position.X) &&
        b.State == (key == "neutral" ? 8811 : 120) && b.Facing == want &&
        b.Position == a.Position && replay.Player1.Facing == b.Facing && replay.Player1.State == b.State &&
        replay.Player1.Position == b.Position && replay.RngState == after.RngState;
    if (!ok) issues.Add(key);
    results.Add(new { key, ok, want, previous = new { a.State, a.Facing, a.Hit.InGuardDistance, a.Position },
        opponent = before.Player2.Position, current = new { b.State, b.Facing, b.Position },
        replay = new { replay.Player1.State, replay.Player1.Facing, replay.Player1.Position } });
}
using var output=File.Open(args[2],FileMode.CreateNew);
JsonSerializer.Serialize(output, new { core=args[3], issues, results },new JsonSerializerOptions { WriteIndented=true });
return issues.Count == 0 ? 0 : 1;
