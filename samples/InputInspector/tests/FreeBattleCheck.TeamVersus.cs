using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ikemen.Godot;

public partial class FreeBattleCheck
{
    private async Task CheckTeamVersus()
    {
        await WaitFor(() => FocusText() == "VS Mode", "title VS Mode");
        // The second controller can enter the mode without taking over the first side.
        await Press(Key.J);
        await WaitFor(() => FocusText() == "Quick Match", "VS submenu");
        await Press(Key.Down);
        await WaitFor(() => FocusText() == "Team Versus", "Team Versus focus");
        await Press(Key.J);
        await WaitFor(() => Visible("P1TeamModeMenu") && Visible("P2TeamModeMenu"), "both Team Versus selectors");
        await SelectTeamVersusRoster();
        await Press(Key.D);
        await Press(Key.F);
        bool suppress = OS.GetCmdlineUserArgs().Contains("--expect-roster-skip");
        if (!suppress)
        {
            bool zeroTime = OS.GetCmdlineUserArgs().Contains("--zero-vs-time");
            await WaitFor(() => Visible("ScreenpackVersusOrder") && Visible("ScreenpackStageCaption") &&
                FocusText() is null, "Team Versus order screen");
            if (zeroTime) await RequirePendingOrder(8, "neither team confirmed");
            await Press(Key.G);
            await Press(Key.F);
            if (Fighters() != 0) throw new InvalidOperationException("P1 confirmation started the match while P2 order was unconfirmed.");
            // Exceed the authored done.time with just P1 ready. K chooses P2's
            // second member first, leaving one automatic pick on each team.
            if (zeroTime) await RequirePendingOrder(45, "P2 pending past done.time");
            if (zeroTime) await CheckOrderScan();
            else
            {
                await Press(Key.K);
                await Press(Key.J);
            }
        }
        await WaitFor(() =>
        {
            if (suppress && Visible("ScreenpackVersusOrder"))
                throw new InvalidOperationException("A P2 vsscreen=0 member must bypass ordering.");
            return Fighters() == 4;
        }, "four selected fighters", limit: 300);

        // Sprites can appear while the fixture's short introduction still owns the input clock.
        for (int frame = 0; frame < 10; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await Press(Key.D, frames: 7);
        await Press(Key.Left, frames: 7);
        for (int attempt = 0; attempt < 8 && Fighters() > 0; attempt++)
            await Press(Key.F, frames: 4);
        await WaitFor(() => Visible("P1TeamModeMenu") && Visible("P2TeamModeMenu") && Fighters() == 0,
            "settlement and return to both selectors", limit: 900);
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Team Versus", "return to the Team Versus row");
        GD.Print(suppress
            ? "PASS Team Versus keeps the selected lineup when a P2 roster member disables VS"
            : "PASS Team Versus keeps both controllers independent, uses both battle orders and returns after a match");
    }

    private async Task CheckOrderScan()
    {
        // Observe the state sent to the actual presenter, not a second order implementation.
        static object? Read(object instance, string field) =>
            (instance.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic) ??
                throw new MissingFieldException(instance.GetType().Name, field)).GetValue(instance);

        var host = FindChildren("*", "Node", true, false).OfType<VersusMode>().Single();
        var flow = Read(host, "localVersus")!;
        var presenter = Read(flow, "versus")!;
        bool first = OS.GetCmdlineUserArgs().Contains("--p2-first");
        bool pad = OS.GetCmdlineUserArgs().Contains("--p2-pad");
        void Send(bool pressed)
        {
            if (!pad) { SendKey(first ? Key.J : Key.K, pressed); return; }
            using var button = new InputEventJoypadButton
            {
                Device = 4, ButtonIndex = first ? JoyButton.A : JoyButton.B, Pressed = pressed
            };
            Input.ParseInputEvent(button);
            Input.FlushBufferedEvents();
        }

        void Check(int step, int expected)
        {
            var p1 = (ScreenpackVersusOrderState)Read(presenter, "firstOrder")!;
            var p2 = (ScreenpackVersusOrderState)Read(presenter, "secondOrder")!;
            if (p1.Confirmed != 2 || p2.Confirmed != expected)
                throw new InvalidOperationException($"VS order step {step}: expected 2/{expected}, got {p1.Confirmed}/{p2.Confirmed}.");
            GD.Print($"order-scan step={step} p1={p1.Confirmed} p2={p2.Confirmed}");
        }

        Check(0, 0);
        Send(true);
        // The confirming scan counts as the first of the 36 done ticks.
        // Background preparation may delay launch, not the request to leave.
        int leave = first ? 36 : 37;
        for (int step = 1; step <= leave; step++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (step == 1) Send(false);
            if (step <= 2) Check(step, step == 1 && !first ? 1 : 2);
            bool leaving = !ReferenceEquals(Read(host, "localVersus"), flow) || (bool)Read(flow, "leavingAfterLoad")!;
            if (leaving != (step == leave))
                throw new InvalidOperationException($"VS order step {step}: leaving={leaving}, expected departure at {leave}.");
        }
        GD.Print($"order-scan leave-request={leave}");
    }

    private async Task RequirePendingOrder(int frames, string phase)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            if (!Visible("ScreenpackVersusOrder") || Fighters() != 0)
                throw new InvalidOperationException($"Left VS early: {phase}, frame {frame}.");
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    private async Task SelectTeamVersusRoster()
    {
        // Both native transitions can arrive before the next UI tick.
        await Press(Key.S, frames: 0);
        await Press(Key.Down, frames: 0);
        await Press(Key.J);
        await WaitFor(() => Visible("P1TeamModeMenu") && !Visible("P2TeamModeMenu"), "P2 team lock with P1 still choosing");
        await Press(Key.J);
        await Press(Key.K);
        await Press(Key.F);
        await WaitFor(() => !Visible("P1TeamModeMenu") && FocusText() == "North", "P1 team lock");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Ridge", "original duplicate-selection rule");
        await Press(Key.G);
        await WaitFor(() => Visible("ScreenpackStageCaption"), "stage selection");
    }
}
