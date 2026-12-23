using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SoundOperandOrderChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/sound-operands.def";
        ModifySoundChecks.WriteSound(Path.Combine(game, "chars/hit-confirm/operands.snd"), samples: 1800);
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("sound = trainingdummy.snd", "sound = operands.snd")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = sound-operands.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/sound-operands.zss"), """
            [StateDef -4]
            if InputTime(m) > 0 {
                Var(25) := 0;
                if InputTime(m) = 1 {
                    PlaySnd { value: 3,0; channel: 1;
                        stopongethit: (Var(25) := Var(25)*10+5);
                        loopcount: (Var(25) := Var(25)*10+4)*0-1;
                        priority: (Var(25) := Var(25)*10+3);
                        loop: (Var(25) := Var(25)*10+2);
                        freqmul: (Var(25) := 1); }
                }
                if InputTime(m) = 2 {
                    ModifySnd { channel: 1;
                        stopongethit: (Var(25) := Var(25)*10+5);
                        loop: (Var(25) := Var(25)*10+4);
                        position: (Var(25) := Var(25)*10+3)*0;
                        priority: (Var(25) := Var(25)*10+2);
                        freqmul: (Var(25) := 1); }
                }
                if InputTime(m) = 3 {
                    PlayBGM { bgm: ""; volume: 37; loop: (Var(26) := BgmVar(volume));
                        freqmul: (Var(25) := Var(25)*10+2); loopcount: (Var(25) := 1); }
                }
                if InputTime(m) = 4 {
                    ModifyBGM { position: (Var(25) := Var(25)*10+2); freqmul: (Var(25) := 1); }
                }
                DisplayToClipboard { text: "%d:%d"; params: Var(25), Var(26); }
            }
            """);

        var match = (setup with { Player1 = actor }).Load(game).Start(783);
        match.ObserveMusicScriptState(new(null, 0, 0, 81, null));
        var first = Step(match, "12345:0");
        var second = Step(match, "12345:0");
        if (first.Player1.SoundChannels.Single(c => c.Channel == 1) is not { Loop: true } voice ||
            second.Player1.SoundChannels.Single(c => c.Channel == 1).Voice != voice.Voice)
            throw new Exception("The ordered ModifySnd packet did not keep the original looping voice.");
        if (Step(match, "12:37").MusicCommands is not [CombatMusicCommand.SetVolume { Percent: 37 }, CombatMusicCommand.Stop])
            throw new Exception("Volume must be applied in the packet before stopping the stream.");
        var noController = match.CaptureSnapshot().Restore();
        match.ObserveMusicControllerOpened();
        if (Step(match, "12:37").MusicCommands is not [CombatMusicCommand.Modify { Frequency: 1, Position: 12 }] ||
            Step(noController, "0:37").MusicCommands.Count != 0)
            throw new Exception("ModifyBGM must read frequency before position only when a controller exists.");
        Console.WriteLine("PASS PlaySnd/ModifySnd/PlayBGM/ModifyBGM ordered side effects and in-packet volume readback");

        static CombatFrame Step(FightingMatch run, string expected)
        {
            var frame = run.Step(new(run.NextFrame, InputBits.M, default));
            if (frame.Player1.DebugClipboard is not [var actual] || actual != expected)
                throw new Exception($"Expected sound operands {expected}, got {frame.Player1.DebugClipboard?.FirstOrDefault()}.");
            return frame;
        }
    }
}
