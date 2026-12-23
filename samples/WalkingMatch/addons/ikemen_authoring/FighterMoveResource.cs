using Godot;

namespace Ikemen.Authoring;

public enum CancelContact { Hit, Guarded, Contact, Any }

[GlobalClass]
public partial class FighterMoveResource : Resource
{
    [Export] public int StateNumber { get; set; }
    [Export] public int ActionNumber { get; set; }
    [Export] public int RecoveryState { get; set; }
    [ExportGroup("HitDef")]
    [Export] public int HitDefAt { get; set; }
    [Export] public string AttackAttribute { get; set; } = "S, NA";
    [Export] public Vector2I Damage { get; set; }
    [Export] public Vector2I HitPause { get; set; }
    [Export] public Vector2I GuardPause { get; set; }
    [Export] public int HitStun { get; set; }
    [Export] public int GuardStun { get; set; }
    [Export(PropertyHint.MultilineText)] public string OtherHitParameters { get; set; } = "";
    [ExportGroup("Cancel")]
    [Export] public int CancelToState { get; set; } = -1;
    [Export] public string CancelCommand { get; set; } = "";
    [Export] public Vector2I CancelWindow { get; set; }
    [Export] public CancelContact RequiredContact { get; set; } = CancelContact.Hit;
}
