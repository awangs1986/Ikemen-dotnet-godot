using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Netplay;
using Ikemen.Godot;

public partial class NetplayButtonAssistCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            string root = OS.GetCmdlineUserArgs()[0];
            foreach (bool enabled in new[] { false, true })
            {
                await Check(root, enabled, rollback: false);
                await Check(root, enabled, rollback: true);
            }
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task Check(string root, bool enabled, bool rollback)
    {
        const InputBits raw = InputBits.Right | InputBits.A;
        var first = enabled ? InputBits.Right : raw;
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", plan => plan);
        string ini = Path.Combine(root, $"netplay-button-assist-{enabled}-{rollback}.ini");
        string baseline = File.ReadAllText(Path.Combine(root, "save/config.ini"));
        File.WriteAllText(ini, baseline + $"""

        [Input]
        ButtonAssist = {(enabled ? 1 : 0)}
        [Netplay]
        RollbackNetcode = {(rollback ? 1 : 0)}

        """);
        var plan = modes.Open(root, ["-config", ini], persist: false);
        if (plan.Configuration.ButtonAssist != enabled)
            throw new Exception("The test did not load its intended button-assist flag.");

        int port;
        using (var reserve = new TcpListener(IPAddress.Loopback, 0))
        {
            reserve.Start();
            port = ((IPEndPoint)reserve.LocalEndpoint).Port;
        }
        using var host = new DesktopNetplaySession(plan, DefaultInputBindings.CreateSource(), port, null, 0, recordPublicReplay: false);
        using var guest = new DesktopNetplaySession(plan, DefaultInputBindings.CreateSource(), port, "127.0.0.1", 0, recordPublicReplay: false);
        using var right = new StringName(GodotInputSource.ActionName(1, InputBits.Right));
        using var a = new StringName(GodotInputSource.ActionName(1, InputBits.A));
        Input.ActionPress(right);
        Input.ActionPress(a);
        try
        {
            await Pair(host.CompleteConnection, guest.CompleteConnection);
            if (host.UsesRollback != rollback || guest.UsesRollback != rollback)
                throw new Exception("Peers negotiated a different transport from the intended fixture.");

            await Pair(() => AssertFrame(host.ReadInput(-1), raw), () => AssertFrame(guest.ReadInput(-1), raw));
            host.Synchronize(1, forRollbackBattle: rollback);
            guest.Synchronize(1, forRollbackBattle: rollback);
            await Pair(host.CompleteSynchronization, guest.CompleteSynchronization);
            if (!rollback)
            {
                await Pair(() => AssertFrame(host.ReadBattleInput(-1, true), first),
                           () => AssertFrame(guest.ReadBattleInput(-1, true), first));
                await Pair(() => AssertFrame(host.ReadBattleInput(0, true), raw),
                           () => AssertFrame(guest.ReadBattleInput(0, true), raw));
            }
            else
            {
                var (left, _) = host.OpenRollbackPeer();
                var (rightPeer, _) = guest.OpenRollbackPeer();
                int notReadySamples = 0;
                if (left.TrySampleAndSendInput(0, () => { notReadySamples++; return default; }, out _) ||
                    notReadySamples != 0)
                    throw new Exception("UDP sampled a local controller before a wire slot was ready.");
                await Wait(() =>
                {
                    left.Poll();
                    rightPeer.Poll();
                    return left.Ready && rightPeer.Ready;
                });
                Send(left, host, 0, true, first);
                Send(rightPeer, guest, 0, true, first);
                Send(left, host, 1, true, raw);
                Send(rightPeer, guest, 1, true, raw);
                Send(left, host, 2, false, raw);
                Send(rightPeer, guest, 2, false, raw);
                int gotLeft = 0, gotRight = 0;
                await Wait(() =>
                {
                    left.Poll();
                    rightPeer.Poll();
                    Drain(left, ref gotLeft);
                    Drain(rightPeer, ref gotRight);
                    return gotLeft == 3 && gotRight == 3;
                });
                void Drain(RollbackPeer peer, ref int count)
                {
                    while (peer.TryReadInput(out var packet))
                    {
                        if (packet.Frame != count || packet.Input.Buttons != (count == 0 ? first : raw))
                            throw new Exception($"Remote UDP frame {packet.Frame} had unexpected buttons {packet.Input.Buttons}.");
                        count++;
                    }
                }
            }
            GD.Print($"PASS {(rollback ? "UDP rollback" : "TCP delay")} button assist {(enabled ? "enabled" : "disabled")}, local menu remains raw");
        }
        finally
        {
            Input.ActionRelease(right);
            Input.ActionRelease(a);
        }
    }

    private static void Send(RollbackPeer peer, DesktopNetplaySession session, int tick, bool active, InputBits expected)
    {
        if (!peer.TrySampleAndSendInput(tick, () => session.SampleRollbackLocal(tick, active), out var sample) ||
            sample.Buttons != expected)
            throw new Exception($"Local UDP {tick}: expected {expected}, got {sample.Buttons}.");
    }

    private static bool AssertFrame(TwoPlayerInputFrame? frame, InputBits expected)
    {
        if (frame is not { } input) return false;
        if (input.Player1 != expected || input.Player2 != expected)
            throw new Exception($"Confirmed TCP {input.Tick}: expected {expected} both slots, got {input.Player1}/{input.Player2}.");
        return true;
    }

    private Task Pair(Func<bool> first, Func<bool> second)
    {
        bool one = false, two = false;
        return Wait(() =>
        {
            one |= !one && first();
            two |= !two && second();
            return one && two;
        });
    }

    private async Task Wait(Func<bool> ready)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            if (elapsed.ElapsedMilliseconds > 4000) throw new TimeoutException("Local netplay did not reach the expected phase.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }
}
