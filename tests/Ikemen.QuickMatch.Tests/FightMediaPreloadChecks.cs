using Ikemen.Core;

internal static class FightMediaPreloadChecks
{
    internal static void Run(string game, string fighter)
    {
        const string system = "reference/preload-system.def", fight = "reference/preload-fight.def";
        const string sprite = "reference/preload-fx.sff", animation = "reference/preload-fx.air";
        File.WriteAllText(Path.Combine(game, system), "[Info]\nname = Prepared fight test\n[Files]\nfight = preload-fight.def\n");
        var definition = File.ReadAllText(Path.Combine(game, "reference/fight.def"));
        if (definition.Contains("[Files]", StringComparison.OrdinalIgnoreCase))
            definition = definition.Replace("[Files]", "[Files]\nfightfx.sff = preload-fx.sff\nfightfx.air = preload-fx.air",
                StringComparison.OrdinalIgnoreCase);
        else definition = "[Files]\nfightfx.sff = preload-fx.sff\nfightfx.air = preload-fx.air\n" + definition;
        File.WriteAllText(Path.Combine(game, fight), definition);
        var charPath = Path.GetDirectoryName(fighter)!;
        File.Copy(Path.Combine(game, charPath, "robot.sff"), Path.Combine(game, sprite));
        File.Copy(Path.Combine(game, charPath, "robot.air"), Path.Combine(game, animation));
        var startup = DesktopStartup.Load(game, ["-config", "reference/config.ini", "-r", system], persist: false);
        if (new ScreenpackAssets(startup).ReadStartupFightDefinition() != fight)
            throw new InvalidOperationException("Wrong authored fight fixture.");
        var flags = new Dictionary<string, string>
        {
            ["-p1"] = fighter,
            ["-p2"] = fighter,
            ["-s"] = "stages/robot-duel.def",
        };

        var first = QuickVersusMatch.Load(startup, flags).Definition;
        var second = QuickVersusMatch.Load(startup.SnapshotForMatchLoad(), flags).Definition;
        var firstVisuals = first.FightVisuals ?? throw new InvalidOperationException("Missing first prepared fight visual data");
        var nextVisuals = second.FightVisuals ?? throw new InvalidOperationException("Missing second prepared fight visual data");
        if (!ReferenceEquals(firstVisuals.Sprites, nextVisuals.Sprites) ||
            !ReferenceEquals(firstVisuals.Actions, nextVisuals.Actions))
            throw new InvalidOperationException("Match snapshots must reuse the exact boot-decoded assets.");
        string original = first.AssetHashes[sprite];
        File.AppendAllText(Path.Combine(game, sprite), "\n");
        var edited = QuickVersusMatch.Load(startup, flags).Definition;
        var editedVisuals = edited.FightVisuals ?? throw new InvalidOperationException("Missing edited fight visual data");
        if (ReferenceEquals(firstVisuals.Sprites, editedVisuals.Sprites) || original == edited.AssetHashes[sprite] ||
            !ReferenceEquals(firstVisuals.Actions, editedVisuals.Actions))
            throw new InvalidOperationException("Edited sprite bytes must invalidate only that decoded resource and retain match hash checks.");
        Console.WriteLine("PASS prepared fight media is reused by match snapshots but changed bytes invalidate the decoded asset");
    }
}
