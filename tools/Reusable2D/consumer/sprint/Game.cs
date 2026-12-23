using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

public sealed partial class Game : ConsumerGame
{
    private ProgressBar life = null!;
    private Label clock = null!;

    protected override void RegisterModes(DesktopGameModes<RegisteredMatch> modes)
    {
        life = GetNode<ProgressBar>("OpponentLife");
        clock = GetNode<Label>("Clock");
        modes.Register("game/sprint", startup => new(startup, ReadMatchSetup(startup)));
    }

    protected override void PresentHud(CombatFrame frame)
    {
        life.Value = frame.Player2.Life;
        clock.Text = $"SPRINT  ·  {frame.Time} TICKS  ·  {frame.Round.Finish}";
    }
}
