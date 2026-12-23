using System;
using System.Threading.Tasks;
using Godot;

public partial class FreeBattleCheck
{
    private async Task CheckVersusMusic(string variant)
    {
        int selectRate = variant == "no-select" ? 0 : 22050;
        int versusRate = variant == "different" ? 32000 : selectRate;
        await WaitFor(() => FocusText() == "VS Mode", "title before music check");
        Observe("title", 16000);
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Quick Match", "Quick Match");
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "select music");
        var selected = Observe("select", selectRate);
        await SelectBoth(Key.F, Key.G);
        await Press(Key.Right);
        await Press(Key.F);
        await WaitFor(() => Visible("ScreenpackStageCaption") && FocusText() is null, "Versus music");
        var versus = Observe("vs", versusRate);
        if ((variant is "missing" or "same") && selected != versus)
            throw new InvalidOperationException("VS restarted the current selection stream.");
        await Press(Key.Escape);
        await WaitFor(() => Visible("TeamModeMenu") && Fighters() == 0, "select after Versus cancellation");
        var returned = Observe("return", selectRate);
        if ((variant is "missing" or "same") && returned != selected)
            throw new InvalidOperationException("Returning to select restarted its uninterrupted stream.");
        GD.Print($"PASS VS music {variant}");

        (ulong Stream, ulong Playback) Observe(string phase, int expected)
        {
            var voice = MusicVoice();
            if (expected == 0)
            {
                if (voice?.Stream is not null || voice?.Playing == true)
                    throw new InvalidOperationException($"{phase}: expected the explicit select interrupt to stop music.");
                GD.Print($"VS music {variant} {phase} silent");
                return default;
            }
            if (voice?.Stream is not AudioStreamWav wave || wave.MixRate != expected ||
                !voice.Playing || !voice.HasStreamPlayback())
                throw new InvalidOperationException($"{phase}: expected active {expected} Hz music.");
            var ids = (wave.GetInstanceId(), voice.GetStreamPlayback().GetInstanceId());
            GD.Print($"VS music {variant} {phase} rate={wave.MixRate} stream={ids.Item1} playback={ids.Item2}");
            return ids;
        }
    }
}
