using System;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal sealed partial class ArcadeFlow
{
    private Action? resumeAfterRollback;

    internal bool ReadyForReplaySync => cooperativeSelection?.ReadyForReplaySync
        ?? page is Page.Versus or Page.Continue or Page.Result;

    internal void AdvanceSynchronized(TwoPlayerInputFrame frame, InputBits pressed1, InputBits pressed2)
    {
        if (cooperativeSelection is { } selection)
        {
            selection.AdvanceReplay(frame, pressed1, pressed2);
            return;
        }

        InputBits pressed = pressed1 | pressed2;
        switch (page)
        {
            case Page.Intro:
                if (introCanCancel && (pressed & introCancel) != 0) introCommand = StoryboardCommand.Cancel;
                else if ((pressed & introSkip) != 0) introCommand = StoryboardCommand.SkipScene;
                AdvanceIntro();
                break;
            case Page.Versus:
                // refresh samples the command list before the delay connection advances to the next input.
                AdvanceVersus();
                if (versus is null) break;
                if ((pressed & versusCancel) != 0) requestedVersusExit = VersusExit.Selection;
                else if (requestedVersusExit == VersusExit.None &&
                    ((pressed1 & versusSkip) != 0 || (pressed & versusDone) != 0))
                    requestedVersusExit = VersusExit.Battle;
                break;
            case Page.Continue:
                // MotifContinue checks logical controller 1 even with two players on the human side.
                continueInput |= ReadContinue(pressed1);
                AdvanceContinue(frame);
                break;
            default:
                AdvancePostMatchScreens(frame, pressed);
                break;
        }
    }

    internal bool? BeginRollbackSettlement(VersusBattle battle)
    {
        resumeAfterRollback = BeginSettlement(battle);
        return RollbackScreenSounds();
    }

    internal bool? AdvanceRollbackSettlement(InputBits pressed1, InputBits pressed2)
    {
        // RollbackMatch already stepped the actors. Advance only the motif on this confirmed frame.
        if (results is { } result)
        {
            var cancel = ScreenpackMenuKeys.ParseMask(result.Layout.CancelKeys);
            if (StepCampaignResults(((pressed1 | pressed2) & cancel) != 0))
                resumeAfterRollback = FinishCampaignResults();
        }
        else if (StepContinue(ReadContinue(pressed1)))
            resumeAfterRollback = FinishContinue();
        else
            continueView!.Present();

        return RollbackScreenSounds();
    }

    internal void CompleteRollbackSettlement(VersusBattle battle)
    {
        var resume = resumeAfterRollback ?? throw new InvalidOperationException("The Arcade results are still active.");
        resumeAfterRollback = null;
        FinishSettledBattle(battle, resume);
    }

    private bool? RollbackScreenSounds() => resumeAfterRollback is not null
        ? null : results?.Layout.CharacterSounds ?? continueLayout.CharacterSounds;

    private ContinueInput ReadContinue(InputBits pressed)
    {
        ContinueInput input = ContinueInput.None;
        if ((pressed & continueMove) != 0) input |= ContinueInput.Move;
        if ((pressed & continueDone) != 0) input |= ContinueInput.Done;
        if ((pressed & continueSkip) != 0) input |= ContinueInput.Skip;
        return input;
    }

    private void AfterBattle(Action resume)
    {
        if (synchronizeAfterBattle is null)
        {
            resume();
            return;
        }
        // game() synchronizes after all in-match overlays and before the campaign draws its next opponent.
        synchronizeAfterBattle(seed =>
        {
            selectionSeed = seed;
            resume();
        });
    }
}
