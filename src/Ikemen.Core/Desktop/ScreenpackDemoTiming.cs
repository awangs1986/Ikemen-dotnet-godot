// Ikemen GO v1.0.0 src/motif.go MotifDemo and [Demo Mode] in defaultMotif.ini.
// See THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core;

public sealed record ScreenpackDemoSettings(bool Enabled, int TitleWait, int FightEnd, bool ShowBars,
    bool PlayFightMusic, bool StopTitleMusic, string CancelKeys, ScreenpackTitleFades Fades)
{
    /// <summary>Completed demos to return directly to the title before the ranking and intro.</summary>
    public int IntroWaitCycles { get; init; } = 1;
    // The original motif stores these flags even when the attract UI does not use them.
    internal bool SelectEnabled { get; init; }
    internal bool VersusEnabled { get; init; }
    internal bool DebugInfo { get; init; }

    public static ScreenpackDemoSettings Load(DesktopStartupPlan startup) => Load(startup.Motif, startup.Language);

    internal static ScreenpackDemoSettings Load(DesktopConfiguration motif, string language)
    {
        const string section = "Demo Mode";
        var settings = new ScreenpackMenuStyle.Settings(null, motif, section, language);
        return new(!settings.Contains("enabled") || settings.Flag("enabled"), settings.Integer("title.waittime", 600),
            settings.Integer("fight.endtime", 1500), settings.Flag("fight.bars.display"), settings.Flag("fight.playbgm"),
            settings.Flag("fight.stopbgm"), settings.Value("cancel.key") ?? "a, b, c, x, y, z, s, m",
            ScreenpackTitleFades.Load(motif, language, section, 50))
        {
            IntroWaitCycles = settings.Integer("intro.waitcycles", 1),
            SelectEnabled = settings.Flag("select.enabled"),
            VersusEnabled = settings.Flag("vsscreen.enabled"),
            DebugInfo = settings.Flag("debuginfo"),
        };
    }
}

/// <summary>Steps the motif fades and end timer after gameplay on each demo logic tick.</summary>
public sealed class ScreenpackDemoTiming
{
    private readonly ScreenpackDemoSettings settings;
    private readonly Func<int, int>? animationLength;
    private ScreenpackColorFade fade;
    private bool initialized, leaving;
    private int counter;

    public ScreenpackDemoTiming(ScreenpackDemoSettings settings) : this(settings, null) { }

    public ScreenpackDemoTiming(ScreenpackDemoSettings settings, Func<int, int>? animationLength)
    {
        this.settings = settings;
        this.animationLength = animationLength;
        fade = CreateFade(settings.Fades.Enter, entering: true);
    }

    // rect.go Fade.init uses the actual AIR length instead of the color duration
    // whenever the action resolves. An absent/empty action retains the color fallback.
    private ScreenpackColorFade CreateFade(ScreenpackFadeStyle style, bool entering) =>
        new(style, entering, style.Animation < 0 ? 0 : animationLength?.Invoke(style.Animation) ?? 0);

    public ScreenpackFadeStyle Style => leaving ? settings.Fades.Leave : settings.Fades.Enter;
    public int? AnimationTick => Active ? fade.SampleAnimation(steppedAtInit: false) : null;
    public byte Alpha => fade.Alpha;
    public bool Active => initialized && !(leaving && !fade.IsFading);
    public ScreenpackSoundCue? Sound { get; private set; }

    public bool Advance(bool cancel)
    {
        Sound = null;
        // The motif initializes on the first tick after its step phase.
        if (!initialized)
        {
            initialized = true;
            return false;
        }

        if (fade.IsFirstFrame) Sound = Style.Sound;
        fade.Advance();
        if (!leaving && (counter++ == settings.FightEnd || cancel))
        {
            leaving = true;
            fade = CreateFade(settings.Fades.Leave, entering: false);
        }
        return leaving && !fade.IsFading;
    }
}
