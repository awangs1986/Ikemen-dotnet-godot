using System.Numerics;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ScreenpackCommandListChecks
{
    internal static void Run()
    {
        var game = Directory.CreateTempSubdirectory("ikemen-command-list-");
        try
        {
            File.WriteAllText(Path.Combine(game.FullName, "config.ini"), "[Config]\nSystem=native\nMotif=theme.def\n");
            File.WriteAllText(Path.Combine(game.FullName, "theme.def"), """
                [Pause Menu]
                movelist.text.text = No commands
                movelist.window.visibleitems = 5
                [Training Pause Menu]
                movelist.title.text = Drill: %s
                movelist.title.uppercase = 1
                movelist.window.visibleitems = 2
                """);
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("native", plan => plan);
            var startup = modes.Open(game.FullName, ["-config", "config.ini"], persist: false);
            var layout = ScreenpackCommandList.Load(startup, ScreenpackTrainingPause.Section, new Vector2(320, 240));
            var first = new FighterMoveList(1, "Kira", "<#f0f000>Lead</>\t\t_DF^X\n\tCenter\n\nLast\n");
            var second = new FighterMoveList(2, "Rae", "");
            var page = new CommandListNavigation();
            page.Open(layout, [first, second]);

            if (layout.FighterTitle(page.Name) != "DRILL: KIRA" || page.Rows.Count != 4 ||
                !page.Rows[0].SequenceEqual(new CommandListRun[]
                {
                    new("Lead", 1, null, new CommandListColor(240, 240, 0)),
                    new("^X", -1, new CommandListGlyph(24, 0), null),
                    new("_DF", -1, new CommandListGlyph(43, 0), null)
                }) || page.Rows[1].Single().Alignment != 0 || page.Rows[2].Length != 0)
                throw new Exception("The authored command text, color, columns and direction glyphs must keep their layout.");
            if (!page.Scroll(1) || !page.Scroll(1) || page.Scroll(1) || page.FirstRow != 2 ||
                !page.MoveFighter(1) || page.Name != "Rae" || page.Rows[0].Single().Text != "No commands" ||
                !page.MoveFighter(1) || page.Name != "Kira" || page.FirstRow != 2)
                throw new Exception("The command list must clamp scrolling and remember each character's position.");
            page.Open(layout, [first with { Text = "An alternate list" }, second]);
            if (page.FirstRow != 0 || page.Rows[0].Single().Text != "An alternate list")
                throw new Exception("A changed movelist must replace the old rows and reset the scroll position.");
            Console.WriteLine("PASS Command List reads original glyph IDs and columns, switches fighters and keeps per-fighter scroll");
        }
        finally
        {
            game.Delete(recursive: true);
        }
    }
}
