using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class FightFxSoundPrefixChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/fightfx-sound.def";
        const string fight = "reference/fightfx-sound-fight.def";
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, setup.Fight))
            .Replace("[Files]", "[Files]\ncommon.snd = prefix-default.snd\nfx1 = prefix-pack.def"));
        File.WriteAllText(Path.Combine(game, "reference/prefix-pack.def"),
            "[Info]\nprefix = probe\n[Files]\nsnd = prefix-pack.snd");
        ModifySoundChecks.WriteSound(Path.Combine(game, "reference/prefix-default.snd"), 1200);
        ModifySoundChecks.WriteSound(Path.Combine(game, "reference/prefix-pack.snd"), 2400);
        ModifySoundChecks.WriteSound(Path.Combine(game, "chars/hit-confirm/prefix-private.snd"), 1800);
        var character = File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("sound = trainingdummy.snd", "sound = prefix-private.snd")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = fightfx-sound.zss");
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/fightfx-sound.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                PlaySnd { channel: 1; value: F3,0; }
                PlaySnd { channel: 2; value: S3,0; }
                PlaySnd { channel: 3; value: probe 3,0; }
                PlaySnd { redirectid: (P2,ID); channel: 4; value: F3,0; }
            }
            """);
        Check("\"PrObE\"", "probe", 2400);
        Check("s", null, 1800);
        Check("missing", "missing", 0);
        Check("", "f", 1200);
        Console.WriteLine("PASS FightFX prefix follows the redirected performer, respects explicit and missing banks and reaches the actual sound lookup");

        void Check(string prefix, string? library, int samples)
        {
            File.WriteAllText(Path.Combine(game, actor), character.Replace("[Info]", $"[Info]\nfightfx.prefix = {prefix}"));
            var definition = (setup with { Player1 = actor, Fight = fight }).Load(game);
            var frame = definition.Start(783).Step(new(0, InputBits.M, default));
            Expect(1, 1, library, samples);
            Expect(1, 2, null, 1800);
            Expect(1, 3, "probe", 2400);
            Expect(2, 4, "f", 1200);

            void Expect(int slot, int channel, string? resolved, int length)
            {
                var sound = frame.SoundEvents.SingleOrDefault(e => e.Slot == slot && e.Channel == channel && !e.Stopped);
                if (length == 0 ? sound is not null :
                    sound is null || sound.FromFightEffects != (resolved is not null) ||
                    sound.EffectLibrary != (resolved == "f" ? null : resolved) ||
                    definition.GetSound(sound)?.Samples != length)
                    throw new Exception($"FightFX prefix {prefix} chose the wrong sound on P{slot}, channel {channel}: {sound}.");
            }
        }
    }
}
