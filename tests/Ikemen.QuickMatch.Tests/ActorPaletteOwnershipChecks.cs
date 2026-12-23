using Ikemen.Core.Combat;

internal static class ActorPaletteOwnershipChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string script = """
            [Statedef -3]
            if RoundState = 2 && TeamSide = 1 && Map(palette_fired) = 0 {
                Map(palette_fired) := 1;
                PalFX { redirectid: (P2, ID) + ((Map(redirects) := Map(redirects) + 1) - 1);
                        time: 3; add: 73 * Map(redirects) + TeamSide, 0, 0; }
                PowerSet { value: 10 * Map(redirects); }
            }
            """;
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string fighter = Path.Combine(folder, "actor-palette-test.def");
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, fighter),
            definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = actor-palette-test.zss"));
        File.WriteAllText(Path.Combine(game, folder, "actor-palette-test.zss"), script);

        var match = (setup with { Player1 = fighter, Player2 = fighter }).Load(game).Start(783);
        bool seen = false;
        for (int frameIndex = 0; frameIndex < 14; frameIndex++)
        {
            var frame = match.Step(new(match.NextFrame, default, default));
            if (frame.Player1.PaletteEffect is not null)
                throw new InvalidOperationException("Redirected PalFX incorrectly changed the executing actor.");
            if (frame.Player2.PaletteEffect is not { } active) continue;
            if (active.Add.Red != 74 || frame.Player1.Hit.Power != 10)
                throw new InvalidOperationException($"PalFX arguments did not use the caller or redirect was not evaluated once: {active}, {frame.Player1.Hit.Power}.");
            seen = true;
        }
        if (!seen)
            throw new InvalidOperationException("PalFX did not affect its resolved opponent.");
        Console.WriteLine("PASS actor PalFX evaluates the redirect once, uses caller data and changes only the recipient");
    }
}
