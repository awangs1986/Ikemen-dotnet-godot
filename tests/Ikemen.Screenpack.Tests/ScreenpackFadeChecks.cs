using System.Numerics;
using Ikemen.Core;

internal static class ScreenpackFadeChecks
{
    internal static void Run()
    {
        var game = Directory.CreateTempSubdirectory("screenpack-fade-");
        try
        {
            File.WriteAllText(Path.Combine(game.FullName, "config.ini"), "[Config]\nSystem=native-fade\nLanguage=fr\n");
            File.WriteAllText(Path.Combine(game.FullName, "system.def"), """
                [Title Info]
                fadein.time = 8
                fadein.col = 70,40,10
                fadein.anim = -1
                fadeout.time = 8
                fadeout.col = 100,160,220
                fadeout.anim = -1
                [Option Info]
                fadein.time = 9
                fadein.col = 3,4,5
                fadein.anim = 601
                fadein.localcoord = 640,480
                fadeout.time = 4
                fadeout.col = 100,160,220
                fadeout.anim = 602
                [fr.Option Info]
                fadein.time = 0
                fadein.col = 70,40,10
                fadeout.anim = 603
                """);
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("native-fade", startup => startup);
            var startup = modes.Open(game.FullName, ["-config","config.ini","-r","system.def"], persist: false);
            var title = ScreenpackTitleFades.Load(startup);
            Check(Style(title.Enter) == (8, 70, 40, 10, -1)
                && Style(title.Leave) == (8, 100, 160, 220, -1), "Title Info solid time and color binding");
            var options = ScreenpackTitleFades.Load(startup, "Option Info");
            Check(Style(options.Enter) == (0, 70, 40, 10, 601)
                && Style(options.Leave) == (4, 100, 160, 220, 603)
                && options.Enter.AnimationLocalSize == new Vector2(640, 480), "Options local values overlay only authored keys");
            CheckRun(new(title.Enter, entering: true), [255, 255, 223, 191, 159, 127, 95, 63, 31], null);
            CheckRun(new(title.Leave, entering: false), [0, 31, 63, 95, 127, 159, 191, 223, 255], null);
            CheckRun(new(options.Enter, entering: true), [], null);
            CheckRun(new(options.Enter, entering: true, animationLength: 4), [0, 0, 0, 0, 0], [0, 0, 1, 2, 3]);
            CheckRun(new(options.Leave, entering: false, animationLength: 2), [0, 0, 0], [0, 0, 1]);
            CheckRun(new(options.Leave, entering: false), [0, 63, 127, 191, 255], null);
            Console.WriteLine("PASS Title and Options effective fade settings, color boundaries and AIR override clock");
        }
        finally { game.Delete(recursive: true); }
    }

    private static (int, int, int, int, int) Style(ScreenpackFadeStyle s) =>
        (s.Time, s.Red, s.Green, s.Blue, s.Animation);

    private static void CheckRun(ScreenpackColorFade fade, int[] alpha, int[]? animation)
    {
        for (int i = 0; i < alpha.Length; i++)
        {
            Check(fade.IsActive && fade.Alpha == alpha[i] && fade.AnimationTick == animation?[i]
                && fade.IsFirstFrame == (i == 0) && fade.IsLastFadingFrame == (i == alpha.Length - 2)
                && fade.IsFading == (i < alpha.Length - 1), "Fade samples and input gating at the active/fading edge");
            fade.Advance();
        }
        Check(!fade.IsActive && !fade.IsFading && fade.Alpha == 0 && fade.AnimationTick is null, "Inactive fade after terminal sample");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
}
