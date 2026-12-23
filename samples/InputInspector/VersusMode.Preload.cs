using System;
using System.Threading;
using Ikemen.Core;
using Ikemen.Godot;

public partial class VersusMode
{
    private CancellationTokenSource? selectionPreloadCancellation;
    private ScreenpackSelectionAssets? selectionPreload;
    private MenuTransition? afterSelectionPreload;
    private ScreenpackLoadingWait? selectionWaitLayout;
    private DesktopStoryboardSequence? selectionWaitStoryboard;
    private GodotScreenpackPreloadWait? selectionWaitView;

    private bool SelectionPreloadReady => selectionPreload is not { Completion.IsCompleted: false };

    private void StartSelectionPreload(SelectRoster roster)
    {
        var plan = Startup.SnapshotForMatchLoad();
        selectionPreloadCancellation = new();
        var cancellation = selectionPreloadCancellation.Token;
        selectionPreload = new(plan, roster, cancellation);
    }

    private ScreenpackSelectionAssets? SelectionAssets(DesktopStartupPlan plan) =>
        ReferenceEquals(plan, Startup) ? selectionPreload : null;

    private void WaitForSelectionPreload(Action next, bool force = false) =>
        WaitForSelectionPreload(new MenuTransition(next), force);

    private void WaitForSelectionPreload(MenuTransition transition, bool force = false)
    {
        if ((!force && Startup.BootLoadingMode != 1) || SelectionPreloadReady)
        {
            transition.Run();
            return;
        }

        afterSelectionPreload = transition;
        screenpackMenu!.Hide();
        selectionWaitLayout ??= ScreenpackMenuStyle.ReadLoadingWait(Startup);
        if (selectionWaitLayout.Storyboard is { } path)
        {
            selectionWaitStoryboard = new(this, Startup, music, devices, [path]);
            if (selectionWaitStoryboard.Advance(loadingReady: false)) return;
            selectionWaitStoryboard = null;
        }
        selectionWaitView = new(this, screenpackAssets!, selectionWaitLayout);
    }

    private bool AdvanceSelectionPreload()
    {
        if (selectionPreload?.Completion is { IsFaulted: true } failed) failed.GetAwaiter().GetResult();
        if (afterSelectionPreload is not { } transition) return false;
        if (SelectionPreloadReady)
        {
            CloseSelectionWait();
            screenpackMenu!.Resume();
            transition.Run();
        }
        else if (selectionWaitStoryboard?.Advance(loadingReady: false) != true)
        {
            selectionWaitStoryboard = null;
            if (selectionWaitView is null) selectionWaitView = new(this, screenpackAssets!, selectionWaitLayout!);
            else selectionWaitView.Advance();
        }
        return true;
    }

    private void CloseSelectionWait()
    {
        afterSelectionPreload = null;
        selectionWaitStoryboard?.Dispose();
        selectionWaitStoryboard = null;
        selectionWaitView?.Dispose();
        selectionWaitView = null;
    }
}
