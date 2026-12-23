// Bind a scripted ModifyBGCtrl3D to a real two-node stage in the shipping Core.
using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

static class Live
{
    public static void Run(string[] args)
    {
        var output = Path.GetFullPath(args[1]);
        var root = Path.Combine(output, "game");
        ZipFile.ExtractToDirectory(args[0], root);
        const string hero = "chars/hit-confirm/robot.def", probe = "chars/hit-confirm/edges.def";
        const string stage = "stages/robot-duel.def", fight="reference/fight.def", config="reference/config.ini";
        var mods = Path.Combine(root,"chars/hit-confirm");
        File.WriteAllText(Path.Combine(root, probe), File.ReadAllText(Path.Combine(root, hero))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = edges.cns"));
        File.WriteAllText(Path.Combine(root,stage),File.ReadAllText(Path.Combine(root,stage))
            .Replace("autoturn = 1", "autoturn = 0")
            .Replace("[BGDef]", "[BGDef]\nmodel = edges.gltf") + """

            [BGCtrlDef]
            [BGCtrl3D]
            type = Visible
            ctrlid = 17
            time = 0, 96
            value = 1
            """);
        File.WriteAllText(Path.Combine(root,"stages/edges.gltf"), """
            {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0,1]}],
             "nodes":[{"extras":{"id":17}},{"extras":{"id":18}}]}
            """);
        foreach (var mode in new[]{"active","muted","absent"})
        {
            string name = "modifybgctrl3d-" + mode;
            string controller = mode == "absent" ? "" : $"""
                [State -4, target]
                type = ModifyBGCtrl3D
                trigger1 = GameTime = 6{(mode == "muted" ? " && Var(29) = 1" : "")}
                id = 17
                value = 0
                """;
            string script = $"""
                [Statedef -4]
                {controller}

                """;
            File.WriteAllText(Path.Combine(mods,"edges.cns"), script);
            File.WriteAllText(Path.Combine(output,name+".cns"), script);
            var match = MatchDefinition.Load(root,probe,hero,stage,fight,config).Start(783);
            object Sample(FightingMatch run)
            {
                var f = run.Step(new(run.NextFrame,InputBits.None,InputBits.None));
                if (f.Contacts.Count != 0 || f.RoundRestarted) throw new InvalidOperationException(name);
                return new
                {
                    T=f.ScriptGameTime, f.Tick, f.RngState, f.Player1.SpritePriority,
                    Model=f.StageModel is not null, Hidden=f.StageModel?.HiddenIds?.Order().ToArray(),
                    Warnings=run.ConsoleHistory.ToArray()
                };
            }
            var frames = new List<object>();
            var cuts = new List<(int, FightingMatchSnapshot)>();
            for (int i = 0; i < 12; ++i)
            {
                frames.Add(Sample(match));
                if (i is 1 or 2 or 6) cuts.Add((i + 1, match.CaptureSnapshot()));
            }
            File.WriteAllText(Path.Combine(output,name+".json"), JsonSerializer.Serialize(frames));
            foreach (var (cut, freeze) in cuts)
            {
                var fork = freeze.Restore();
                var copy = JsonSerializer.Serialize(Enumerable.Range(cut, frames.Count - cut).Select(_ => Sample(fork)).ToArray());
                File.WriteAllText(Path.Combine(output,name+"-"+cut+".json"),copy);
                if (copy != JsonSerializer.Serialize(frames.Skip(cut))) throw new InvalidOperationException(name+" restore "+cut);
            }
            foreach (var frame in JsonSerializer.SerializeToElement(frames).EnumerateArray())
            {
                int gt=frame.GetProperty("T").GetInt32();
                var hidden=frame.GetProperty("Hidden");
                bool expected=mode=="active" && gt>=7;
                bool visible=hidden.ValueKind==JsonValueKind.Null || hidden.GetArrayLength()==0;
                if (!frame.GetProperty("Model").GetBoolean() || visible==expected ||
                    expected && (hidden.GetArrayLength()!=1 || hidden[0].GetUInt32()!=17))
                    throw new Exception("Wrong node visibility " + name + " " + gt);
            }
        }

    }
}
