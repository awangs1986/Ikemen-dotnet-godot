using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core.Sprites;

public partial class ArcadeGameSettingsCheck
{
    private async Task CheckTurnsRecovery(string root, bool unsaved, bool reopened, bool legacyValue)
    {
        await Enter("Options");
        await Enter("Game Settings");
        await Enter("Turns Settings");
        if (legacyValue)
        {
            await FocusItem("Turns Recovery Bonus    27.700001%");
            await Press(Key.D);
            await WaitFor(() => FocusText() == "Turns Recovery Bonus    28.200001%", "off-grid persisted bonus advances");
            await Press(Key.A);
            await WaitFor(() => FocusText() == "Turns Recovery Bonus    27.700001%", "off-grid bonus returns");
            CheckSaved(0, 27.7f);
            GD.Print("PASS Turns recovery displays and adjusts authored off-grid values at the original precision");
            return;
        }
        await FocusItem(reopened ? "Turns Recovery Base    0.5%" : "Turns Recovery Base    0%");
        if (!reopened)
        {
            await Press(Key.A);
            await Press(Key.F);
            await WaitFor(() => FocusText() == "Turns Recovery Base    0%", "left bound and confirm");
            await Press(Key.D);
            await WaitFor(() => FocusText() == "Turns Recovery Base    0.5%", "base increases in half-percent steps");
            await FocusItem("Turns Recovery Bonus    99.5%");
            await Press(Key.D);
            await Press(Key.D);
            await WaitFor(() => FocusText() == "Turns Recovery Bonus    100%", "bonus increases to its upper bound");
            await Press(Key.A);
            await WaitFor(() => FocusText() == "Turns Recovery Bonus    99.5%", "bonus decreases in half-percent steps");
            await Press(Key.D);
        }
        await FocusItem("Turns Recovery Bonus    100%");
        CheckSaved(reopened ? 0.5f : 0, reopened ? 100 : 99.5f);
        await Press(Key.Escape);
        await Press(Key.Escape);
        await Enter(unsaved || reopened ? "Return Without Saving" : "Save and Return");
        CheckSaved(unsaved ? 0 : 0.5f, unsaved ? 99.5f : 100);
        await FocusItem("Arcade");
        await StartArcadeFight(team: false);

        string spritePath = Path.Combine(root, "chars/hit-confirm/robot.sff");
        var sprites = IndexedSpriteArchive.Decode(File.ReadAllBytes(spritePath), spritePath);
        var expected = sprites.Rgba(sprites.Find(20, 1)!, 1);
        await WaitFor(() =>
        {
            using var image = Fighters().MinBy(fighter => fighter.Position.X)?.Texture.GetImage();
            return image is not null && image.GetData().SequenceEqual(expected);
        }, "fighter script reads the current base and bonus");
        GD.Print($"PASS Turns recovery delivers 0.5% and 100% to the next match ({(reopened ? "reopened" : unsaved ? "in-session" : "saved")})");

        void CheckSaved(float expectedBase, float expectedBonus)
        {
            string config = Path.Combine(root, "save/config.ini");
            float Read(string key) => float.Parse(File.ReadLines(config)
                .Select(row => row.Split('=', 2, StringSplitOptions.TrimEntries))
                .Single(fields => fields.Length == 2 && fields[0].Equals(key, StringComparison.OrdinalIgnoreCase))[1],
                CultureInfo.InvariantCulture);
            if (Read("Turns.Recovery.Base") != expectedBase || Read("Turns.Recovery.Bonus") != expectedBonus)
                throw new InvalidDataException("Turns recovery options were saved at the wrong time or with the wrong value.");
        }
    }
}
