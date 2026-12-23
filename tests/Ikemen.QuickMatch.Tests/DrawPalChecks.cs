using System.Buffers.Binary;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class DrawPalChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string fighter = "chars/hit-confirm/draw-pal.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = draw-pal.zss")
            .Replace("anim = robot.air", "anim = draw-pal.air")
            .Replace("sprite = robot.sff", "sprite = draw-pal.sff"));

        // In P1's copy only, sprite 0,1 uses palette slot 1 (key 1,2).
        // Sprite 0,0 and both of P2's originals still use slot 0 (key 1,1).
        var bytes = File.ReadAllBytes(Path.Combine(folder, "robot.sff"));
        int header = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(36)) + 28;
        if (bytes[15] != 2 || BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(header)) != 0x10000 ||
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(header + 24)) != 0)
            throw new InvalidOperationException("Expected robot SFFv2 second header to be 0,1 with palette 0.");
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(header + 24), 1);
        File.WriteAllBytes(Path.Combine(folder, "draw-pal.sff"), bytes);
        File.WriteAllText(Path.Combine(folder, "draw-pal.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + """

            [Begin Action 8791]
            0,0,0,0,1
            0,1,0,0,1
            777,1,0,0,1
            -1,0,0,0,-1
            """);
        string script = Path.Combine(folder, "draw-pal.zss");
        File.WriteAllText(script, """
            [Statedef -4]
            if !IsHelper && RoundState = 2 {
                Var(58) := Var(58) + 1;
                if Var(58) = 1 {
                    ChangeAnim { value: 8791; }
                    Helper { id: 71; stateno: 8792; ownpal: 0; }
                    Helper { id: 72; stateno: 8792; ownpal: 1; }
                }
                if Var(58) = 3 {
                    ChangeAnim { value: 8791; elem: 1; }
                    RemapPal { source: 1,1; dest: 1,2; }
                }
                if Var(58) = 4 {
                    RemapPal { source: -1,0; dest: -1,0; }
                    ChangeAnim { value: 8791; elem: 2; }
                }
                if Var(58) = 5 { ChangeAnim { value: 8791; elem: 2; spriteplayerno: 2; } }
                if Var(58) = 6 {
                    ChangeAnim { value: 8791; }
                    RemapSprite { source: 0,0; dest: 0,1; }
                }
                if Var(58) = 7 { ChangeAnim { value: 8791; elem: 3; } }
                if Var(58) = 8 { ChangeAnim { value: 8791; elem: 4; } }
                if Var(58) = 9 { ChangeAnim { value: -2; } }
                if Var(58) = 3 {
                    DisplayToClipboard { text: "%d:%d %d %d %d %v"; params:
                        DrawPal(group), DrawPal(index), PalNo, (Helper(71), DrawPal(index)),
                        (Helper(72), DrawPal(index)), (PlayerID(999999), DrawPal(group)); }
                } else {
                    DisplayToClipboard { text: "%d:%d %v"; params: DrawPal(group), DrawPal(index), SpriteVar(image); }
                }
            }
            [Statedef 8792; type: S; movetype: I; physics: N; anim: 0;]
            if Time = 0 { ChangeAnim { value: 0; elem: 1; } }
            """);
        var scenario = setup with { Player1 = fighter, Player1Palette = 1 };
        var match = scenario.Load(game).Start(783);
        Check(match, "0:0 0"); // ChangeAnim without elem has a preview but no sampled sprite.
        var saved = match.CaptureSnapshot();
        foreach (var session in new[] { match, saved.Restore() })
        {
            Check(session, "1:1 1"); // SpriteVar previews the next frame. DrawPal does not.
            Check(session, "1:2 1 2 1 (Undefined)");
            Check(session, "1:2 1");
            Check(session, "1:1 1");
            Check(session, "1:2 1");
            Check(session, "0:0 (Undefined)");
            Check(session, "0:0 (Undefined)");
            Check(session, "0:0 (Undefined)");
        }

        File.WriteAllText(script, "[Statedef -4]\nVar(58) := DrawPal(number);\n");
        try
        {
            scenario.Load(game);
            throw new InvalidOperationException("DrawPal accepted an unknown selector.");
        }
        catch (StateCompileException error) when (error.Message.Contains("Invalid DrawPal argument", StringComparison.Ordinal))
        { }
        Console.WriteLine("PASS DrawPal uses the sampled sprite, live actor palette, donor SFF and redirected helper maps across restore");

        static void Check(FightingMatch session, string expected)
        {
            var actual = session.Step(new(session.NextFrame, default, default)).Player1.DebugClipboard?.SingleOrDefault();
            if (actual != expected)
                throw new InvalidOperationException($"DrawPal step {session.NextFrame}: expected {expected}, got {actual}.");
        }
    }
}
