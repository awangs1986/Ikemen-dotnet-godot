using System;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class RenderCheck
{
    private void CheckLifebarActionSound(string root, string variant)
    {
        const string fighter = "chars/hit-confirm/arity.def";
        var definition = MatchDefinition.Load(root, fighter, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 1);
        var host = new Node();
        AddChild(host);
        using var audio = new MatchSoundPlayer(host, definition);
        var match = definition.Start(783);
        bool invalid = variant == "invalid-redirect";
        bool missing = variant == "missing-index";
        bool refresh = variant == "refresh";
        bool plays = !invalid && !missing;
        var expected = new LifebarActionSound(81, variant == "screen-alias" ? 0 : missing ? 4 : 1,
            variant == "common" ? "f" : variant == "screen-alias" ? "s" : "");
        int samples = variant == "common" ? 1700 : variant == "screen-alias" ? 800 : 900;
        int observed = 0;

        for (int tick = 0; tick < 12; tick++)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            bool authored = frame.ScriptGameTime == 8 || refresh && frame.ScriptGameTime == 9;
            bool emitted = authored && !invalid;
            var cues = frame.LifebarActionSounds ?? [];
            Require(cues.SequenceEqual(emitted ? new[] { expected } : Array.Empty<LifebarActionSound>()),
                $"Wrong sound request at game tick {frame.ScriptGameTime}.");
            if (emitted)
            {
                observed++;
                var resolved = definition.GetLifebarActionSound(cues.Single());
                Require(missing ? resolved is null : resolved?.Samples == samples,
                    $"Wrong authored sound bank/member for {variant}.");
            }
            if (authored && refresh)
                Require(frame.LifebarActions?.Count == 1, "Duplicate visual action was not refreshed in place.");
            if (!refresh)
                Require(frame.LifebarActions is null, "A sound-only action queued visual artwork.");

            audio.Present(frame);
            var before = host.GetChildren().OfType<AudioStreamPlayer>()
                .Where(voice => voice.Name.ToString().StartsWith("FightAnnouncement", StringComparison.Ordinal)).ToArray();
            if (plays && authored)
            {
                Require(before.Any(voice => voice.Stream is AudioStreamWav { MixRate: 8000 } wav &&
                    wav.LoopEnd == samples), $"The real Godot WAV voice did not receive the {variant} clip.");
            }
            if (!plays || frame.ScriptGameTime < 8)
                Require(before.Length == 0, "An unresolved or not-yet-authored sound reached the WAV sink.");

            audio.Present(frame);
            Require(before.SequenceEqual(host.GetChildren().OfType<AudioStreamPlayer>()
                .Where(voice => voice.Name.ToString().StartsWith("FightAnnouncement", StringComparison.Ordinal))),
                "Presenting the same combat frame recreated a sound voice.");
        }
        Require(observed == (invalid ? 0 : refresh ? 2 : 1), "The fixture did not see the expected sound ticks.");
        GD.Print($"PASS LifebarAction {variant}: exact sound requests and existing Godot WAV host");
    }
}
