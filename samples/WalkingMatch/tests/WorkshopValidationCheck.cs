using System;
using Godot;
using Ikemen.Authoring;

public partial class WorkshopValidationCheck : Node
{
    public override void _Ready()
    {
        string editedFile = $"user://workshop-check-{Guid.NewGuid():N}.tres";
        try
        {
            var stage = GD.Load<PackedScene>("res://authoring/MoveWorkshop.tscn").Instantiate<MoveWorkshop>();
            var res = (FighterMovesResource)ResourceLoader.Load("res://authoring/HitConfirmMoves.tres", "", ResourceLoader.CacheMode.IgnoreDeep);
            if (ResourceSaver.Save(res, editedFile) != Error.Ok) throw new Exception("Could not save an independent fighter.");
            res = (FighterMovesResource)ResourceLoader.Load(editedFile, "", ResourceLoader.CacheMode.IgnoreDeep);
            stage.Player1Moves = res;
            stage.Player2Moves = null; // Both a Godot-authored and an untouched legacy fighter in this match.
            AddChild(stage);
            var valid = stage.ActiveMatch ?? throw new Exception(stage.ValidationMessage);
            void Rejected(string field)
            {
                if (stage.ReloadMoves(false) || stage.ActiveMatch != valid || !stage.ValidationMessage.Contains(field))
                    throw new Exception($"Invalid {field} replaced the active match or lost the field diagnostic.");
            }

            res.Moves[0].ActionNumber = 9999;
            Rejected("Moves[200].ActionNumber");
            res.Moves[0].ActionNumber = 200;
            res.Moves[0].CancelWindow = new(5, 2);
            Rejected("Moves[200].CancelWindow");
            res.Moves[0].CancelWindow = new(2, 4);
            res.Actions[0].Elements[1].Sprite = new(9000, 4);
            Rejected("Actions[200].Elements[1].Sprite");
            res.Actions[0].Elements[1].Sprite = new(200, 0);
            if (!stage.ReloadMoves(false) || stage.ActiveMatch == valid || stage.ValidationMessage != "")
                throw new Exception("A corrected fighter could not replace the previous compiled definition.");
            var corrected = stage.ActiveMatch;
            var edit = (FighterMovesResource)ResourceLoader.Load(editedFile, "", ResourceLoader.CacheMode.IgnoreDeep);
            edit.Moves[0].CancelWindow = new(6, 2);
            if (ResourceSaver.Save(edit, editedFile) != Error.Ok || stage.ReloadMoves(true) || stage.ActiveMatch != corrected)
                throw new Exception("A saved invalid resource replaced the running match.");
            edit.Moves[0].CancelWindow = new(4, 5);
            if (ResourceSaver.Save(edit, editedFile) != Error.Ok || !stage.ReloadMoves(true) || stage.ActiveMatch == corrected)
                throw new Exception("Hot reload did not pick up the repaired file.");
            GD.Print("AUTHORING_VALIDATION_OK action window sprite corrected");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
        finally
        {
            System.IO.File.Delete(ProjectSettings.GlobalizePath(editedFile));
        }
    }
}
