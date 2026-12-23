// Ikemen GO v1.0.0 start.lua: f_selectVersus.
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

internal sealed partial class LocalVersusFlow
{
    private readonly VersusOrder?[] versusOrders = new VersusOrder?[2];
    private IReadOnlyList<Pick>? cpuVersusOrder;
    private InputBits versusSkip;
    private int orderElapsed;
    private bool AwaitingOrder => versusOrders.Any(order => order is { Complete: false });
    private bool AcceptsVersusInputDuringFade =>
        page == Page.Versus && fade is { IsEntering: true } && (AwaitingOrder || mode == Mode.Watch);
    private bool EnablesVersusOrder => mode != Mode.Watch && !IsVersusCoop && versusLayout.OrderSelection;

    private void ShowTeamVersus()
    {
        if (EnablesVersusOrder)
        {
            for (int index = 0; index < sides.Length; index++)
            {
                var side = sides[index];
                if (side.Picks.Count < 2) continue;
                if (side.Number == 2 && selectionController.HasValue)
                {
                    // Quick Match assigns the second side to the CPU.
                    var shuffled = side.Picks.ToArray();
                    for (int last = shuffled.Length - 1; last > 0; last--)
                    {
                        int other = random.Next(last + 1);
                        (shuffled[last], shuffled[other]) = (shuffled[other], shuffled[last]);
                    }
                    cpuVersusOrder = shuffled;
                    continue;
                }

                var keys = Enumerable.Range(0, side.Picks.Count).Select(member =>
                    ScreenpackMenuKeys.ReadMask(startup, VersusSection, $"p{member * 2 + side.Number}.key"));
                var order = new VersusOrder(side.Picks, keys.ToArray());
                order.Accept(_ => false);
                versusOrders[index] = order;
            }
        }

        versusSkip = Binding(VersusSection, "skip.key", InputBits.S);
        versus = new(surface, startup, versusLayout, Portraits(TeamPicks(0)), Portraits(TeamPicks(1)),
            pickedStage!, motifSprites, stages.Number, selectionAssets: selectionAssets);
        if (!AwaitingOrder && (versusOrders.Any(order => order is not null) || cpuVersusOrder is not null))
            PresentConfirmedOrder();
        else PresentOrder(time: null);
    }

    private bool HandleVersusOrder(InputEvent input)
    {
        if (!HasTeams || mode == Mode.Watch) return false;
        bool awaiting = AwaitingOrder;
        foreach (var side in sides)
        {
            if (selectionController.HasValue && side.Number == 2) break;
            int controller = Controller(side);
            if (devices.MatchesPress(controller, input, versusSkip))
            {
                foreach (var order in versusOrders) order?.Finish();
                FinishVersus();
                return true;
            }

            var sideOrder = versusOrders[side.Number - 1];
            if (awaiting && sideOrder is { Complete: false })
                sideOrder.QueueLocalPress(key => devices.MatchesPress(controller, input, key));
            else if (!awaiting && devices.MatchesPress(controller, input, versusDone))
            {
                FinishVersus();
                return true;
            }
        }

        return true;
    }

    private void ScanLocalVersusOrder()
    {
        // f_selectVersus scans each side once per UI sample, not once per device
        // event. A last unchosen member behind the scan waits until the next
        // sample, even if there is no new input and the timer is disabled.
        bool changed = false;
        foreach (var order in versusOrders)
            if (order is { Complete: false }) changed |= order.ScanLocal();
        if (!AwaitingOrder) PresentConfirmedOrder();
        else if (changed) PresentOrder(orderElapsed);
    }

    private bool AdvanceVersusOrder()
    {
        if (!AwaitingOrder) return false;
        if (versusLayout.OrderTimer is not { } timer) return true;
        if (orderElapsed > timer.TimeoutFrame)
        {
            foreach (var order in versusOrders) order?.Finish();
            PresentConfirmedOrder();
        }
        else PresentOrder(orderElapsed++);
        return true;
    }

    private void AdvanceSynchronizedVersus(InputBits pressed1, InputBits pressed2)
    {
        bool wasOrdering = AwaitingOrder;
        InputBits pressed = pressed1 | pressed2;
        if (wasOrdering)
        {
            AcceptOrder(versusOrders[0], pressed1);
            AcceptOrder(versusOrders[1], pressed2);
            if (!AwaitingOrder) PresentConfirmedOrder();
            // The VS loop accepts order buttons during fade-in. Its timer starts at counter zero.
            else if (--versusTicks <= versusLayout.Time) AdvanceVersusOrder();
        }
        // The button that completed the order is consumed by the order menu.
        if ((pressed & versusSkip) != 0 ||
            !AwaitingOrder && (--versusTicks <= 0 || !wasOrdering && (pressed & versusDone) != 0))
            FinishVersus();

        void AcceptOrder(VersusOrder? order, InputBits buttons)
        {
            if (order is not { Complete: false }) return;
            if ((buttons & versusSkip) != 0) order.Finish();
            else order.Accept(key => (buttons & key) != 0, finishLastImmediately: false);
        }
    }

    private IReadOnlyList<Pick> OrderedMembers(int index) =>
        versusOrders[index]?.Members ?? (index == 1 ? cpuVersusOrder : null) ?? TeamPicks(index);

    private void PresentConfirmedOrder()
    {
        versus!.PresentTeams(Portraits(OrderedMembers(0)), Portraits(OrderedMembers(1)), versusOrders[0] is not null,
            versusOrders[1] is not null || cpuVersusOrder is not null);
        versusTicks = versusLayout.DoneTime;
        PresentOrder(time: null);
        BeginVersusLoad();
    }

    private void PresentOrder(int? time)
    {
        if (!EnablesVersusOrder) return;
        versus!.PresentOrder(OrderState(0), OrderState(1), time);

        ScreenpackVersusOrderState OrderState(int index)
        {
            int members = sides[index].Picks.Count;
            var order = versusOrders[index];
            if (order is null && (index != 1 || cpuVersusOrder is null)) return default;
            bool? hints = !AwaitingOrder ? true : order is { Complete: false } ? false : null;
            return new(members, order?.ConfirmedCount ?? members, hints);
        }
    }

    private ScreenpackVersusFighter[] Portraits(IReadOnlyList<Pick> team) =>
        team.Select(pick => new ScreenpackVersusFighter(pick.Fighter, Portrait(pick.Fighter.DefinitionPath!), pick.Palette)).ToArray();

    private sealed class VersusOrder(IReadOnlyList<Pick> original, InputBits[] keys)
    {
        private readonly List<int> selected = new();
        private readonly HashSet<InputBits> localPresses = new();
        public int ConfirmedCount => selected.Count;
        public bool Complete => ConfirmedCount == original.Count;
        public IReadOnlyList<Pick> Members => selected.Concat(Enumerable.Range(0, original.Count).Except(selected))
            .Select(index => original[index]).ToArray();

        public void QueueLocalPress(Func<InputBits, bool> pressed)
        {
            // Keep only matching member bindings, never a borrowed Godot event.
            foreach (var key in keys)
                if (key != InputBits.None && pressed(key)) localPresses.Add(key);
        }

        public bool ScanLocal()
        {
            int before = ConfirmedCount;
            Accept(localPresses.Contains, finishLastImmediately: false);
            ClearLocalPresses();
            return ConfirmedCount != before;
        }

        public void ClearLocalPresses() => localPresses.Clear();

        public void Accept(Func<InputBits, bool> pressed, bool finishLastImmediately = true)
        {
            for (int index = 0; index < keys.Length; index++)
            {
                if (selected.Contains(index)) continue;
                if (keys[index] == InputBits.None && selected.Count == index ||
                    keys[index] != InputBits.None && pressed(keys[index]) ||
                    !finishLastImmediately && selected.Count == original.Count - 1)
                    selected.Add(index);
            }
            // Only initialization can immediately finish a keyless prefix.
            if (finishLastImmediately && selected.Count == original.Count - 1) Finish();
        }

        public void Finish()
        {
            ClearLocalPresses();
            for (int index = 0; index < original.Count; index++)
                if (!selected.Contains(index)) selected.Add(index);
        }
    }
}
