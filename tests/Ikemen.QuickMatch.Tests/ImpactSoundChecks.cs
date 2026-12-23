using System.Text;
using Ikemen.Core;
using Ikemen.Core.Audio;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class ImpactSoundChecks
{
    internal static void Run(string game, string fighter)
    {
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string character = File.ReadAllText(Path.Combine(game, fighter));
        File.WriteAllText(Path.Combine(folder, "impact-attacker.def"), character
            .Replace("st4 = round.cns", "st4 = impact.cns")
            .Replace("body.cns", "impact-body.cns")
            .Replace("sound = trainingdummy.snd", "sound = impact-attacker.snd"));
        File.WriteAllText(Path.Combine(folder, "impact-defender.def"), character
            .Replace("body.cns", "impact-defender-body.cns")
            .Replace("sound = trainingdummy.snd", "sound = impact-defender.snd"));
        File.WriteAllText(Path.Combine(folder, "impact-defender-body.cns"), File.ReadAllText(Path.Combine(folder, "body.cns"))
            .Replace("[Data]", "[Data]\nvolumescale = 60"));
        string attackPath = Path.Combine(folder, "impact.cns");
        File.WriteAllText(attackPath, File.ReadAllText(Path.Combine(folder, "round.cns"))
            .Replace("hitsound = -1", "hitsound = S3,0\nhitsound.channel = Const(data.hitsound.channel) + 1")
            .Replace("guardsound = -1", "guardsound = 3,0"));
        string attackerDataPath = Path.Combine(folder, "impact-body.cns");
        string attackerData = File.ReadAllText(Path.Combine(folder, "body.cns"))
            .Replace("[Data]", "[Data]\nvolumescale = 40\nhitsound.channel = 4\nguardsound.channel = 3");
        File.WriteAllText(attackerDataPath, attackerData);
        string stage = "stages/impact-sound.def";
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        WriteSound(Path.Combine(folder, "impact-attacker.snd"), 1200);
        WriteSound(Path.Combine(folder, "impact-defender.snd"), 1800);

        const string fight = "reference/impact-fight.def";
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, "reference/fight.def"))
            .Replace("[Files]", "[Files]\ncommon.snd = impact-effects.snd"));
        WriteSound(Path.Combine(game, "reference/impact-effects.snd"), 2400);

        var definition = MatchDefinition.Load(game, "chars/hit-confirm/impact-attacker.def", "chars/hit-confirm/impact-defender.def",
            stage, fight, "reference/config.ini");
        CheckContact(definition, guarded: false, channel: 5, samples: 1200);
        CheckContact(definition, guarded: true, channel: 3, samples: 2400);

        CheckDesktopPanning(game, stage);

        string sweep = File.ReadAllText(attackPath);
        File.WriteAllText(attackPath, sweep.Replace("\nhitsound.channel = Const(data.hitsound.channel) + 1", ""));
        File.WriteAllText(attackerDataPath, attackerData
            .Replace("hitsound.channel = 4", "hitsound.channel =")
            .Replace("guardsound.channel = 3", "guardsound.channel = , 7"));
        CheckContact(definition.Setup.Load(game), guarded: false, channel: -1, samples: 1200);
        CheckContact(definition.Setup.Load(game), guarded: true, channel: -1, samples: 2400);
        File.WriteAllText(attackerDataPath, attackerData);

        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, fight))
            .Replace("[Files]", "[Files]\nfx1 = impact-named.def"));
        File.WriteAllText(Path.Combine(game, "reference/impact-named.def"),
            "[Info]\nprefix = probe\n[Files]\nsnd = impact-effects.snd");
        File.WriteAllText(attackPath, sweep
            .Replace("type = HitDef", "type = Projectile\nprojanim = 230\nprojid = 42")
            .Replace("attr = S, NA", "attr = S, NP")
            .Replace("hitsound = S3,0", "hitsound = probe 3,0"));
        CheckContact(definition.Setup.Load(game), guarded: false, channel: 5, samples: 2400, projectileId: 42);

        foreach (string field in new[] { "sparkno", "guard.sparkno" })
        {
            File.WriteAllText(attackPath, sweep.Replace($"\n{field} = -1", $"\n{field} = probe 3"));
            try { _ = definition.Setup.Load(game); }
            catch (StateCompileException error) when (error.Diagnostic.Field == field) { continue; }
            throw new Exception($"A named sound pack must not be accepted as a {field} library.");
        }
        Console.WriteLine("PASS named FightFX sounds leave unsupported named spark diagnostics unchanged");

        string lethal = sweep.Replace("damage = 65, 0", "damage = 130, 0");
        WriteSound(Path.Combine(folder, "impact-defender.snd"), 1800, group: 11);
        File.WriteAllText(attackPath, lethal);
        CheckKnockout(definition.Setup.Load(game), muted: false);
        File.WriteAllText(attackPath, lethal + """

            [Statedef -2]
            [State -2, mute the knockout voice]
            type = AssertSpecial
            trigger1 = 1
            flag = nokosnd
            ignorehitpause = 1
            """);
        CheckKnockout(definition.Setup.Load(game), muted: true);
    }

    private static void CheckDesktopPanning(string game, string stage)
    {
        string ini = Path.Combine(game, "reference", "stereo-options.ini");
        File.WriteAllText(ini, File.ReadAllText(Path.Combine(game, "reference", "config.ini"))
            + "\n[Sound]\nStereoEffects = 1\nPanningRange = 30.25\n");
        byte[] saved = File.ReadAllBytes(ini);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", startup => startup);
        string[] arguments = ["-config", "reference/stereo-options.ini", "-p1", "hit-confirm/impact-attacker.def",
            "-p2", "hit-confirm/impact-defender.def", "-s", stage];
        var launch = modes.Open(game, arguments, persist: false);
        var options = new DesktopGameplayOptions(launch);
        var inputs = Enumerable.Range(0, 12).Select(tick =>
            new TwoPlayerInputFrame(tick, tick == 2 ? InputBits.C : InputBits.None, InputBits.None)).ToArray();
        var baseline = QuickVersusMatch.Load(launch).Definition;
        float originalWidth = Width(baseline);
        if (options.Display(DesktopGameplayOption.PanningRange) != "30.25%" || originalWidth <= 0)
            throw new Exception("An authored fractional range must pan the cue toward the right-hand recipient.");

        if (!options.Adjust(DesktopGameplayOption.PanningRange, 1) ||
            options.Display(DesktopGameplayOption.PanningRange) != "31.25%")
            throw new Exception("The panning range must increase by one point without rounding away the decimal.");
        var widened = QuickVersusMatch.Load(launch).Definition;
        float expectedWidth = originalWidth * 31.25f / 30.25f;
        if (MathF.Abs(Width(widened) - expectedWidth) > .00001f ||
            MathF.Abs(Width(Replay(widened)) - expectedWidth) > .00001f)
            throw new Exception("The next desktop match and diagnostic setup must apply the unsaved panning range.");

        if (!options.Adjust(DesktopGameplayOption.StereoEffects, -1))
            throw new Exception("The stereo option did not toggle.");
        var centered = QuickVersusMatch.Load(launch).Definition;
        if (Width(centered) != 0 || Width(Replay(centered)) != 0 ||
            MathF.Abs(Width(QuickVersusMatch.Load(modes.Open(game, arguments, persist: false)).Definition) - originalWidth) > .00001f ||
            !File.ReadAllBytes(ini).SequenceEqual(saved))
            throw new Exception("Stereo off must center the same sound, without saving or affecting another game.");

        options.Save();
        var reopened = modes.Open(game, arguments, persist: false);
        var restored = new DesktopGameplayOptions(reopened);
        if (restored.Display(DesktopGameplayOption.PanningRange) != "31.25%" ||
            restored.Get(DesktopGameplayOption.StereoEffects) != 0 ||
            Width(QuickVersusMatch.Load(reopened).Definition) != 0)
            throw new Exception("The saved stereo option must keep the same sound centered on restart.");

        // Keep the legacy fractional offset until the adjustment crosses the upper bound.
        for (int step = 0; step < 69; step++)
            if (!options.Adjust(DesktopGameplayOption.PanningRange, 1))
                throw new Exception("Panning Range must allow the final step from a fractional value below 100.");
        if (options.Display(DesktopGameplayOption.PanningRange) != "100.25%" ||
            options.Adjust(DesktopGameplayOption.PanningRange, 1))
            throw new Exception("Panning Range must stop accepting increases after crossing the upper bound.");
        Console.WriteLine("PASS Stereo Effects and Panning Range change the next desktop fight, preserve diagnostic playback and save explicitly");

        MatchDefinition Replay(MatchDefinition definition)
        {
            string path = Path.Combine(game, "reference", "stereo-options-replay.json");
            DiagnosticReplay.Write(path, definition, 783, inputs);
            return DiagnosticReplay.Read(path).LoadDefinition(game);
        }

        float Width(MatchDefinition definition)
        {
            var match = definition.Start(783);
            foreach (var input in inputs)
            {
                var frame = match.Step(input);
                if (frame.Contacts is not [{ Attacker: 1, Target: 2 }] ||
                    frame.SoundEvents is not [{ Slot: 1, Group: 3, Channel: 5 } cue]) continue;
                var channels = frame.SoundStereoGains?.Single(gain => gain.Slot == cue.Slot && gain.Voice == cue.Voice);
                return channels is { } pair ? pair.Right - pair.Left : 0;
            }
            throw new Exception("The stereo fixture did not play its contact sound.");
        }
    }

    private static void CheckContact(MatchDefinition definition, bool guarded, int channel, int samples, int? projectileId = null)
    {
        var match = definition.Start(783);
        for (int tick = 0; tick < 12; tick++)
        {
            var frame = match.Step(new(tick, tick == 2 ? InputBits.C : InputBits.None,
                guarded ? InputBits.Right : InputBits.None));
            if (frame.Contacts is not [{ Attacker: 1, Target: 2 } contact]) continue;
            if (contact.Guarded != guarded || contact.ProjectileId != projectileId)
                throw new Exception($"Unexpected guard or projectile on the contact tick: {contact}.");
            string? library = projectileId is null ? null : "probe";
            if (frame.SoundEvents is not [{ Slot: 1, Group: 3, Number: 0, VolumeScale: 100, Loop: false, Stopped: false } cue]
                || cue.Channel != channel || cue.FromFightEffects != (guarded || library is not null)
                || cue.EffectLibrary != library || definition.GetSound(cue)?.Samples != samples)
                throw new Exception($"Expected guard={guarded} to play sample length {samples} on channel {channel} at contact. Observed {string.Join(", ", frame.SoundEvents)}.");
            ExpectRightPanning(frame, cue, "A contact cue on the left fighter's channel follows the right fighter receiving it");
            var nextFrame = match.Step(new(tick + 1, InputBits.None, InputBits.None));
            if (nextFrame.SoundEvents.Count != 0)
                throw new Exception("A sweep must start its impact cue once while contact is held.");
            Console.WriteLine(projectileId is not null
                ? "PASS a projectile plays the authored named FightFX on its owner's hit channel"
                : guarded ? $"PASS a guarded sweep plays FightFX on the character's default guard channel {channel}"
                : $"PASS a connecting sweep plays the attacker's SND on channel {channel} at the contact tick");
            return;
        }
        throw new Exception("The impact sound fixture did not make contact.");
    }

    private static void CheckKnockout(MatchDefinition definition, bool muted)
    {
        var match = definition.Start(783);
        bool wasAlive = true;
        for (int tick = 0; tick < 45; tick++)
        {
            var frame = match.Step(new(tick, tick == 2 ? InputBits.C : InputBits.None, InputBits.None));
            var knockoutCues = frame.SoundEvents.Where(sound => sound.Group == 11 && !sound.Stopped).ToArray();
            bool justKnockedOut = wasAlive && !frame.Player2.Recovery.Alive;
            if (justKnockedOut && !muted)
            {
                if (knockoutCues is not [{ Slot: 2, Channel: -1, Number: 0, FromFightEffects: false, VolumeScale: 59.765625f } cue]
                    || definition.GetSound(cue)?.Samples != 1800)
                    throw new Exception("The defeated fighter must play its own SND once when the KO takes effect.");
                ExpectRightPanning(frame, cue, "The right fighter's KO voice plays from the defeated fighter's position");
            }
            else if (knockoutCues.Length != 0)
                throw new Exception("KO audio must wait for defeat and respect NoKOSnd.");
            wasAlive = frame.Player2.Recovery.Alive;
        }
        if (wasAlive) throw new Exception("The KO sound fixture did not finish the opponent.");
        Console.WriteLine(muted
            ? "PASS NoKOSnd silences the defeated fighter without preventing the KO"
            : "PASS the defeated fighter plays its SND once when the KO takes effect");
    }

    private static void ExpectRightPanning(CombatFrame frame, CombatSoundEvent cue, string rule)
    {
        var stereo = frame.SoundStereoGains?.SingleOrDefault(gain => gain.Slot == cue.Slot && gain.Voice == cue.Voice);
        if (stereo is not { } gain || !(gain.Right > gain.Left))
            throw new Exception($"{rule}. Observed stereo gains: {stereo}.");
    }

    private static void WriteSound(string path, int samples, int group = 3)
    {
        const int rate = 6000;
        int waveSize = 44 + samples;
        using var writer = new BinaryWriter(File.Create(path), Encoding.ASCII);
        writer.Write("ElecbyteSnd\0"u8);
        writer.Write(4);
        writer.Write(1);
        writer.Write(24);
        writer.Write(0);
        writer.Write(waveSize);
        writer.Write(group);
        writer.Write(0);
        writer.Write("RIFF"u8);
        writer.Write(waveSize - 8);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate);
        writer.Write((short)1);
        writer.Write((short)8);
        writer.Write("data"u8);
        writer.Write(samples);
        for (int i = 0; i < samples; i++) writer.Write(i % 2 == 0 ? (byte)96 : (byte)160);
    }
}
