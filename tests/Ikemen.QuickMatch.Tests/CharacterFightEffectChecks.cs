using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class CharacterFightEffectChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/fx-character.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string source = File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nfightfx.prefix=charfx")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = fx-character.zss");
        int begin = source.IndexOf("[Files]", StringComparison.OrdinalIgnoreCase);
        int end = source.IndexOf("\n[", begin, StringComparison.Ordinal);
        string entries = source[(begin + "[Files]".Length)..(end < 0 ? source.Length : end)];
        string baseFiles = "[Files]\nfx = absent.def, , fx-broken.def, fx-local.def, fx-conflict.def\n" + entries;
        string localized = "[en.Files]\nfx = fx-alt.def\n" + entries;
        File.WriteAllText(Path.Combine(folder, "fx-broken.def"), "[Info]\nprefix=charfx\n[Files]\nsff=absent.sff");
        File.WriteAllText(Path.Combine(folder, "fx-local.def"),
            "[Info]\nprefix=CharFX\n[Files]\nsnd=fx-local.snd\nair=fx-local.air\nsff=robot.sff");
        File.WriteAllText(Path.Combine(folder, "fx-local.air"), "[Begin Action 8711]\n0,0,63,0,30\n");
        File.WriteAllText(Path.Combine(folder, "fx-conflict.def"), "[Info]\nprefix=charfx\n[Files]\nsnd=fx-alt.snd");
        File.WriteAllText(Path.Combine(folder, "fx-alt.def"), "[Info]\nprefix=altfx\n[Files]\nsnd=fx-alt.snd");
        ModifySoundChecks.WriteSound(Path.Combine(folder, "fx-local.snd"), 2400);
        ModifySoundChecks.WriteSound(Path.Combine(folder, "fx-alt.snd"), 1200);
        File.WriteAllText(Path.Combine(folder, "fx-character.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                PlaySnd { channel: 1; value: F3,0; }
                PlaySnd { channel: 2; value: altfx 3,0; }
                Explod { id: 8711; anim: F8711; removetime: -1; }
            }
            """);
        Check(baseFiles + "\n" + localized, true);
        Check(localized + "\n" + baseFiles, false);
        Console.WriteLine("PASS character FX register in localized order, reject partial packs and preserve first alias across SND, AIR, SFF and replay assets");

        void Check(string files, bool includeBase)
        {
            File.WriteAllText(Path.Combine(game, actor), source[..begin] + files + "\n" + (end < 0 ? "" : source[end..]));
            var definition = (setup with { Player1 = actor }).Load(game);
            var frame = definition.Start(783).Step(new(0, InputBits.M, default));
            var local = frame.SoundEvents.SingleOrDefault(e => !e.Stopped && e.Slot == 1 && e.Channel == 1);
            var alternate = frame.SoundEvents.Single(e => !e.Stopped && e.Slot == 1 && e.Channel == 2);
            if (alternate.EffectLibrary != "altfx" || definition.GetSound(alternate)?.Samples != 1200 ||
                (includeBase ? local?.EffectLibrary != "charfx" || definition.GetSound(local)?.Samples != 2400 : local is not null))
                throw new Exception("Character and localized sound banks did not respect registration order.");
            var visual = frame.Explods.SingleOrDefault(e => e.Id == 8711);
            if (includeBase ? visual?.EffectLibrary != "charfx" || visual.Presented.Element?.OffsetX != 63 : visual is not null)
                throw new Exception("Character FightFX AIR/SFF did not follow the same prefix as its SND.");
            if (!definition.CharacterEffectWarnings.Select(w => w.Reference).SequenceEqual(
                    includeBase ? new[] { "absent.def", "fx-broken.def" } : Array.Empty<string>()) ||
                definition.AssetHashes.ContainsKey("chars/hit-confirm/fx-broken.def") ||
                !definition.AssetHashes.ContainsKey("chars/hit-confirm/fx-alt.snd") ||
                new[] { "fx-local.def", "fx-local.snd", "fx-local.air" }
                    .Any(name => definition.AssetHashes.ContainsKey("chars/hit-confirm/" + name) != includeBase))
                throw new Exception("Failed, suppressed or successful character effects leaked the wrong replay dependency.");
        }
    }
}
