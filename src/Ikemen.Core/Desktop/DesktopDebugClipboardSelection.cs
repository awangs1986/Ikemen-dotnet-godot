// Ikemen GO v1.0.0 script.go toggleDebugDisplay and system.go drawDebugText.
// See ../THIRD-PARTY-NOTICES.txt.
using Ikemen.Core.Combat;

namespace Ikemen.Core;

/// <summary>Per-presentation debug cursor. Keeps no actor or clipboard from an earlier frame.</summary>
public sealed class DesktopDebugClipboardSelection
{
    private (int Slot, int Id) cursor = (1, -1);
    private bool helper;

    public bool Visible { get; private set; }

    public void Hide() => Visible = false;

    /// <summary>Shift+D only changes visibility, leaving the cursor intact.</summary>
    public void Toggle() => Visible = !Visible;

    /// <summary>Ctrl+D / Ctrl+Shift+D traverse player slots, then creation IDs, with an off step at either end.</summary>
    public void Cycle(CombatFrame? frame, bool reverse)
    {
        (int Slot, int Id) best = default;
        bool found = false, isHelper = false;
        if (frame is not null)
        {
            ConsiderRoot(frame.Player1);
            ConsiderRoot(frame.Player2);
            if (frame.Partners is { } partners)
                foreach (var partner in partners) ConsiderRoot(partner);
            if (frame.StageActors is { } stage)
                foreach (var actor in stage) ConsiderRoot(actor);
            if (frame.Helpers is { } helpers)
                foreach (var actor in helpers) Consider((actor.Fighter.Slot, actor.Id), true);
        }

        cursor = found ? best : (1, -1);
        helper = isHelper;
        Visible = found;

        // Turns and team roots carry their live ID. Fixed solo and stage roots do not change
        // within this presentation; zero sorts before any helper ID without changing the replay model.
        void ConsiderRoot(FighterFrame actor) => Consider((actor.Slot, actor.Team?.CharacterId ?? 0), false);

        void Consider((int Slot, int Id) key, bool child)
        {
            if (Visible && (reverse ? key.CompareTo(cursor) >= 0 : key.CompareTo(cursor) <= 0)) return;
            if (found && (reverse ? key.CompareTo(best) <= 0 : key.CompareTo(best) >= 0)) return;
            best = key;
            isHelper = child;
            found = true;
        }
    }

    /// <summary>Resolve live text by root slot or helper runtime ID, never by the mutable helper-list index.</summary>
    public FighterFrame? Current(CombatFrame? frame)
    {
        if (!Visible || frame is null) return null;
        if (!helper) return frame.FindPlayer(cursor.Slot);
        if (frame.Helpers is { } helpers)
            foreach (var actor in helpers)
                if (actor.Id == cursor.Id && actor.Fighter.Slot == cursor.Slot) return actor.Fighter;
        return null;
    }
}
