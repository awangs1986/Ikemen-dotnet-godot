using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class StageBackgroundChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string stage = "stages/stage-bg.def";
        const string actor = "chars/hit-confirm/stage-bg.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Stage Background State
            attachedchar = chars/hit-confirm/stage-bg.def
            [BG Back Banner]
            type = normal
            spriteno = 5, 0
            layerno = -1
            delta = 0.6, 0.6
            id = 50
            [BG Left Column]
            type = anim
            actionno = 0
            id = 101
            [BG Right Column]
            type = anim
            actionno = 0
            id = 102
            [Begin Action 0]
            0,0, 0,0, 10
            [Begin Action 1]
            1,0, 0,0, 2
            1,1, 0,0, 20
            """);
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = stage-bg.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/stage-bg.zss"), """
            [StateDef -4]
            if Map(MutationDone) = 0 {
                Map(InitialAction) := StageBGVar(101, 0, actionno);
                Map(InitialDelta) := StageBGVar(50, 0, Delta.X);
                ModifyStageBG { ID: 101; actionno: 1; }
                ModifyStageBG { ID: 50; trans: addalpha; alpha: 0, 256; delta.x: 17.10; delta.y: 0.25; }
                Map(MutationDone) := 1;
            }
            if (Player(1), Life) = 42 {
                ModifyStageBG { ID: 50; delta.x: 3.25; delta.y: StageBGVar(50, 0, Delta.X) / 2; }
            }
            DisplayToClipboard {
                text: "%.0f %.8f | %d %d %.8f %d %.3f";
                params: Map(InitialAction), Map(InitialDelta), StageBGVar(101, 0, actionno),
                        StageBGVar(102, 0, actionno), StageBGVar(50, 0, Delta.X), StageBGVar(101, -1, actionno),
                        StageBGVar(50, 0, Delta.Y);
            }
            """);
        var definition = (original with { Stage = stage }).Load(game);
        if (definition.StageAttachments is not [{ Slot: 9, CompileDiagnostic: null }])
            throw new Exception($"The background probe did not compile: {definition.StageAttachments.Single().CompileDiagnostic?.Message}.");
        var match = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
        var frame = match.Advance(new(0, InputBits.None, InputBits.None)).Combat;
        var fork = match.Fork();
        var next = match.Advance(new(1, InputBits.None, InputBits.None)).Combat;
        var restored = fork.Advance(new(1, InputBits.None, InputBits.None)).Combat;
        // Go 81c6da71 running the matching query on the official Interactive Training Stage.
        foreach (var sample in new[] { frame, next, restored })
        {
            if (sample?.FindPlayer(9)?.DebugClipboard is not ["0 0.60000002 | 1 0 17.10000038 (Undefined) 0.250"])
                throw new Exception($"Incorrect StageBGVar values: {sample?.FindPlayer(9)?.DebugClipboard?.FirstOrDefault()}.");
        }
        var alternate = match.Fork();
        alternate.Match.SetDebugLife(42, 1);
        var edited = alternate.Advance(new(2, InputBits.None, InputBits.None)).Combat;
        var unchanged = match.Advance(new(2, InputBits.None, InputBits.None)).Combat;
        if (frame?.StageBackgroundLayers is not { } first || next?.StageBackgroundLayers is not { } later ||
            restored?.StageBackgroundLayers is not { } restoredLayers || edited?.StageBackgroundLayers is not { } editedLayers ||
            unchanged?.StageBackgroundLayers is not { } unchangedLayers ||
            first[1] is not { ActionNumber: 1, AnimationTicks: 0 } ||
            first[0] is not { DeltaX: 17.10f, DeltaY: .25f, Transparency: { Blend: ScreenpackBackgroundBlend.Add, SourceAlpha: 0, DestinationAlpha: 255 } } ||
            later[1] is not { ActionNumber: 1, AnimationTicks: 1 } || restoredLayers[1] != later[1] ||
            editedLayers[0] is not { DeltaX: 3.25f, DeltaY: 1.625f } ||
            unchangedLayers[0] is not { DeltaX: 17.10f, DeltaY: .25f } ||
            edited?.FindPlayer(9)?.DebugClipboard is not ["0 0.60000002 | 1 0 3.25000000 (Undefined) 1.625"])
            throw new Exception("The presented background must advance its new action immediately and keep forked layer edits independent.");
        Console.WriteLine("PASS ModifyStageBG updates the authored action and delta immediately and rollback retains the stage state");
    }
}
