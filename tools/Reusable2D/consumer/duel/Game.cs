using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

public sealed partial class Game : ConsumerGame
{
    private Label scores = null!;

    protected override void RegisterModes(DesktopGameModes<RegisteredMatch> modes)
    {
        scores = GetNode<Label>("Scores");
        modes.Register("reference/match.lua", startup => new(startup, ReadMatchSetup(startup)));
    }

    protected override void PresentHud(CombatFrame frame) =>
        scores.Text = $"DUEL  ·  ROUND {frame.Round.Number}  ·  {frame.Round.FirstWins}–{frame.Round.SecondWins}   " +
            $"LIFE {frame.Player1.Life}/{frame.Player2.Life}";
}
