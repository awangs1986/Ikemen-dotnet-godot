using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class ArcadeGameSettingsCheck
{
    private async Task CheckRedLife(string root, bool unsaved, bool reopened)
    {
        const string enabled = "Red Life    Yes";
        const string disabled = "Red Life    No";
        string config = Path.Combine(root, "save/config.ini");
        byte[] before = File.ReadAllBytes(config);

        await Enter("Options");
        await Enter("Game Settings");
        await FocusItem(reopened && !unsaved ? disabled : enabled);
        if (!reopened)
        {
            await Press(Key.D);
            await WaitFor(() => FocusText() == disabled, "right toggles Red Life off");
            await Press(Key.A);
            await WaitFor(() => FocusText() == enabled, "left toggles Red Life on");
            await Press(Key.F);
            await WaitFor(() => FocusText() == disabled, "confirm toggles Red Life off");
        }
        CheckUnchanged();
        await Press(Key.Escape);
        await Enter(unsaved || reopened ? "Return Without Saving" : "Save and Return");
        if (unsaved || reopened) CheckUnchanged();
        else CheckSaved(root, "RedLife", expected: false);
        await FocusItem("Arcade");
        await StartArcadeFight(team: false);
        // The character writes Life and RedLife on the first controllable tick.
        for (int tick = 0; tick < 120; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);

        void CheckUnchanged()
        {
            if (!before.SequenceEqual(File.ReadAllBytes(config)))
                throw new InvalidDataException("Red Life changed the INI without Save and Return.");
        }
    }
}
