using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class CameraZoomEffectChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string character = "chars/hit-confirm/zoom-effect.def";
        const string stage = "stages/zoom-effect.def";
        string fighter = File.ReadAllText(Path.Combine(game, original.Player1));
        File.WriteAllText(Path.Combine(game, character),
            fighter.Replace("st4 = round.cns", "st4 = round.cns\nst5 = zoom-effect.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/zoom-effect.zss"), """
            [StateDef -4]
            if Map(ZoomPhase) = 0 {
                Zoom { pos: 24, -12; scale: 2; lag: 0.5; endlag: 0.5; camerabound: 0; time: 1; stagebound: 0; }
                DisplayToClipboard { text: "%d"; params: ZoomVar(scale) = 1 && ZoomVar(time) = 1 && ZoomVar(pos.x) = 0; }
            } else if Map(ZoomPhase) = 1 {
                Zoom { pos: 24; scale: 2; lag: 0.5; endlag: 0.5; }
                DisplayToClipboard {
                    text: "%d";
                    params: ZoomVar(scale) = 1.5 && ZoomVar(pos.x) = 12 && ZoomVar(pos.y) = -6
                        && ZoomVar(lag) = 0.5 && CameraZoom = 1;
                }
            }
            Map(ZoomPhase) := Map(ZoomPhase) + 1;
            """);
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Zoom Effect
            [Camera]
            boundleft = 0
            boundright = 0
            [StageInfo]
            localcoord = 320, 240
            zoffset = 200
            """);
        var setup = original with { Stage = stage, Player1 = character };
        var match = setup.Load(game).StartLive(783);
        var first = match.StepIntro();
        var copy = match.Fork();
        var second = match.StepIntro();
        var release = match.StepIntro();
        if (first.Player1.DebugClipboard is not ["1"] || second.Player1.DebugClipboard is not ["1"])
            throw new Exception("ZoomVar must read current pose and the current controller timer before advancing.");
        RequirePose(first, 12, -6, 1.5f);
        RequirePose(second, 18, -3, 1.75f);
        RequirePose(release, 9, -1.5f, 1.375f);
        RequirePose(copy.StepIntro(), 18, -3, 1.75f);
        RequirePose(copy.StepIntro(), 9, -1.5f, 1.375f);
        for (int i = 0; i < 16; i++)
            release = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
        if (release.ZoomDrawCamera.HasValue) throw new Exception("Zoom release did not clear the effect.");

        const string cnsCharacter = "chars/hit-confirm/zoom-effect-cns.def";
        File.WriteAllText(Path.Combine(game, cnsCharacter),
            fighter.Replace("st4 = round.cns", "st4 = round.cns\nst5 = zoom-effect.cns"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/zoom-effect.cns"), """
            [Statedef -4]
            [State -4, CNS Zoom]
            type = Zoom
            trigger1 = 1
            pos = 24, -12
            scale = 0.5
            """);
        RequirePose((setup with { Player1 = cnsCharacter }).Load(game).StartLive(783).StepIntro(), 0, -12, 1);
        CheckStageBaseScale(game, setup, fighter);
        Console.WriteLine("PASS Zoom runs through CNS and ZSS with separate simulation and draw poses, lag, release and fork");
    }

    private static void CheckStageBaseScale(string game, MatchSetup setup, string fighter)
    {
        const string stage = "stages/zoom-base-scale.def";
        const string character = "chars/hit-confirm/zoom-base-scale.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Zoom Base Scale
            ikemenversion = 1.0.0
            [Camera]
            boundleft = 0
            boundright = 0
            [StageInfo]
            localcoord = 320, 240
            zoffset = 200
            [Scaling]
            topz = 0
            botz = 100
            topscale = 1.5
            botscale = 1.5
            """);
        File.WriteAllText(Path.Combine(game, character),
            fighter.Replace("st4 = round.cns", "st4 = round.cns\nst5 = zoom-base-scale.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/zoom-base-scale.zss"), """
            [StateDef -4]
            if Map(ZoomPhase) = 1 {
                Zoom { pos: 24, -12; scale: 2.5; lag: 0.5; endlag: 0; camerabound: 0; time: 1; stagebound: 0; }
            }
            DisplayToClipboard {
                text: "%f,%f";
                params: CameraZoom, ZoomVar(scale);
            }
            Map(ZoomPhase) := Map(ZoomPhase) + 1;
            """);

        var match = (setup with { Stage = stage, Player1 = character }).Load(game).StartLive(783);
        var before = match.StepIntro();
        var active = match.StepIntro();
        var released = match.StepIntro();
        var after = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));

        RequireBaseScalePose(before, 0, 0, 1, active: false);
        RequireBaseScalePose(active, 12, -6, 1.75f / 1.5f, active: true);
        RequireBaseScalePose(released, 0, 0, 1, active: false);
        RequireBaseScalePose(after, 0, 0, 1, active: false);
        if (active.Player1.DebugClipboard is not ["1.500000,1.000000"] ||
            released.Player1.DebugClipboard is not ["1.500000,1.750000"] ||
            after.Player1.DebugClipboard is not ["1.500000,1.000000"])
            throw new Exception("CameraZoom must retain the stage base scale as the Zoom effect advances and releases.");
    }

    private static void RequireBaseScalePose(CombatFrame frame, float dx, float dy, float scale, bool active)
    {
        float center = (frame.ViewLeft + frame.ViewRight) / 2;
        var expected = new CombatDrawCamera(center + dx, frame.CameraY + dy, scale, BaseScale: 1.5f);
        if (frame.CameraScale != 1.5f || frame.ZoomDrawCamera.HasValue != active || frame.DrawCamera != expected)
            throw new Exception($"Unexpected draw pose {frame.DrawCamera} with simulation scale {frame.CameraScale}.");
    }

    private static void RequirePose(CombatFrame frame, float dx, float dy, float scale)
    {
        float center = (frame.ViewLeft + frame.ViewRight) / 2;
        if (frame.CameraScale != 1 || frame.ViewRight - frame.ViewLeft != 320 ||
            frame.ZoomDrawCamera is not { } pose || pose != new CombatDrawCamera(center + dx, frame.CameraY + dy, scale))
            throw new Exception($"Unexpected Zoom draw pose {frame.ZoomDrawCamera} with simulation scale {frame.CameraScale}.");
    }
}
