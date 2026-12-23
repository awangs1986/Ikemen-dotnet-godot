using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

static class AlphaChecks
{
    public static void Run(string archive, string root)
    {
        ZipFile.ExtractToDirectory(archive, root);
        const string hero = "chars/hit-confirm/robot.def";
        const string probe = "chars/hit-confirm/alpha.def";
        var results = new Dictionary<string, object>();
        foreach (bool zss in new[] { true, false })
        foreach (bool modern in new[] { true, false })
        foreach (string arm in new[] { "absent", "empty", "invalid", "single", "pair", "legacy-sub", "bad-sub" })
        {
            string name = (zss ? "zss-" : "cns-") + (modern ? "ikemen-" : "legacy-") + arm;
            string file = zss ? "alpha.zss" : "alpha.cns";
            string source = File.ReadAllText(Path.Combine(root, hero))
                .Replace("[Info]", modern ? "[Info]\nikemenversion = 1.0" : "[Info]")
                .Replace("st4 = round.cns", "st4 = round.cns\nst5 = " + file);
            File.WriteAllText(Path.Combine(root, probe), source);
            string value = arm switch
            {
                "invalid" or "bad-sub" => "r23_bad",
                "single" => "32",
                "pair" or "legacy-sub" => "32,64",
                _ => ""
            };
            bool sub = arm.EndsWith("-sub", StringComparison.Ordinal);
            string mode = sub ? "sub" : "add";
            string alpha = arm == "absent" ? "" : zss ? $"    alpha: {value};\n" : $"alpha = {value}\n";
            string script = zss ? "[Statedef -4]\nTrans {\n    trans: " + mode + ";\n" + alpha + "}\n"
                : "[Statedef -4]\n[State -4, alpha]\ntype = Trans\ntrigger1 = 1\ntrans = " + mode + "\n" + alpha;
            File.WriteAllText(Path.Combine(root, "chars/hit-confirm", file), script);
            bool reject = zss && arm is ("empty" or "invalid" or "bad-sub");
            try
            {
                var match = MatchDefinition.Load(root, probe, hero, "stages/robot-duel.def",
                    "reference/fight.def", "reference/config.ini").Start(783);
                if (reject) throw new Exception(name + ": accepted malformed alpha");
                var copy = match.CaptureSnapshot().Restore();
                var original = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                var replay = copy.Step(new(copy.NextFrame, InputBits.None, InputBits.None));
                int src = arm is "pair" or "single" || arm == "legacy-sub" && modern ? 32 : 255;
                int dst = arm == "pair" || arm == "legacy-sub" && modern ? 64 : 255;
                if (original.Player1.Transparency is not { } tr || tr.SourceAlpha != src ||
                    tr.DestinationAlpha != dst || replay.Player1.Transparency != tr)
                    throw new Exception(name + ": wrong live or restored blend " + original.Player1.Transparency);
                results.Add(name, new { tr.SourceAlpha, tr.DestinationAlpha, restored = true });
            }
            catch (StateCompileException e) when (reject)
            {
                var d = e.Diagnostic;
                if (d.SourceLine != 4 || d.State != -4 ||
                    !d.Source.EndsWith(file, StringComparison.OrdinalIgnoreCase) ||
                    (arm == "empty" ? d.Controller != "zss" || d.Field != "syntax" || d.ReportedLine != 4 :
                        d.Controller != "trans" || d.Field != "alpha" || d.ReportedLine != 5 || d.Expression != "r23_bad"))
                    throw;
                results.Add(name, new { d.Controller, d.Field, d.Expression, d.SourceLine, d.ReportedLine, d.Message });
            }
        }
        File.WriteAllText(Path.Combine(root, "alpha-results.json"), JsonSerializer.Serialize(results));
    }
}
