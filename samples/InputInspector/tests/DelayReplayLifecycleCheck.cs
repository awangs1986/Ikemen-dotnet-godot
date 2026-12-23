using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Replay;
using Ikemen.Godot;

public partial class DelayReplayLifecycleCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            await Run(args[0], args[1]);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task Run(string content, string output)
    {
        Directory.CreateDirectory(output);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", plan => plan);
        DesktopStartupPlan Plan(string label, bool rollback)
        {
            string config = Path.Combine(output, label + ".ini");
            File.WriteAllText(config, File.ReadAllText(Path.Combine(content, "save/config.ini")) +
                $"\n[Netplay]\nRollbackNetcode = {(rollback ? 1 : 0)}\n");
            return modes.Open(content, ["-config", config], persist: false) with { ContentRoot = Path.Combine(output, label) };
        }

        static ScreenpackMenuItem[] Rows(ScreenpackReplayMenu menu) => menu.Page.Items
            .Where(row => row.Key.EndsWith(".replay", StringComparison.Ordinal)).ToArray();

        var cancelled = Plan("cancelled", false);
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var client = new DesktopNetplaySession(cancelled, DefaultInputBindings.CreateSource(), port, "127.0.0.1", 0);
            using (client)
            using (var socket = await listener.AcceptTcpClientAsync(deadline.Token))
            {
                // A real TCP connection exists. This fixture intentionally never sends a greeting.
                if (client.CompleteConnection() || Rows(new ScreenpackReplayMenu(cancelled)).Length != 0)
                    throw new Exception("A socket awaiting its greeting must not have a replay file.");
                client.Dispose();
                try
                {
                    if (await socket.GetStream().ReadAsync(new byte[1], deadline.Token) != 0)
                        throw new Exception("Cancelling an ungreeted peer must close it without sending data.");
                }
                catch (IOException error) when (error.InnerException is SocketException
                    { SocketErrorCode: SocketError.ConnectionReset or SocketError.ConnectionAborted })
                {
                    // A cancelled connection can close with RST rather than orderly EOF.
                    // The subsequent catalog assertion still requires no replay to have been created.
                }
            }
            if (Rows(new ScreenpackReplayMenu(cancelled)).Length != 0) throw new Exception("Pre-greeting cancellation created a replay.");
        }
        GD.Print("PASS cancel while waiting for greeting closes TCP without a replay row");

        var rejectedHost = Plan("rejected-host", false);
        var rejectedGuest = Plan("rejected-guest", true);
        int rejectPort = FreePort();
        using (var host = new DesktopNetplaySession(rejectedHost, DefaultInputBindings.CreateSource(), rejectPort, null, 0))
        using (var guest = new DesktopNetplaySession(rejectedGuest, DefaultInputBindings.CreateSource(), rejectPort, "127.0.0.1", 0))
        {
            bool hostRejected = false, guestRejected = false;
            await Until(() =>
            {
                hostRejected |= !hostRejected && Rejected(host);
                guestRejected |= !guestRejected && Rejected(guest);
                return hostRejected && guestRejected;
            });
        }
        foreach (var plan in new[] { rejectedHost, rejectedGuest })
        {
            var menu = new ScreenpackReplayMenu(plan);
            using var file = menu.OpenRecording(Rows(menu).Single());
            if (file.Length != 0) throw new Exception("Post-greeting rejection must leave an empty replay row.");
        }
        GD.Print("PASS incompatible post-greeting settings leave one empty row in each real replay catalog");

        var successHost = Plan("success-host", false);
        var successGuest = Plan("success-guest", false);
        ReplaySync timing;
        int successPort = FreePort();
        using (var host = new DesktopNetplaySession(successHost, DefaultInputBindings.CreateSource(), successPort, null, 17))
        using (var guest = new DesktopNetplaySession(successGuest, DefaultInputBindings.CreateSource(), successPort, "127.0.0.1", 0))
        {
            await Until(() => host.CompleteConnection() & guest.CompleteConnection());
            timing = host.Timing;
            bool left = false, right = false;
            await Until(() =>
            {
                left |= !left && host.ReadInput(0).HasValue;
                right |= !right && guest.ReadInput(0).HasValue;
                return left && right;
            });
        }
        foreach (var plan in new[] { successHost, successGuest })
        {
            var menu = new ScreenpackReplayMenu(plan);
            using var file = menu.OpenRecording(Rows(menu).Single());
            var replay = new PublicReplayReader(file);
            var slots = new ReplayControllerInput[ReplayControllerInput.ControllerCount];
            if (replay.ReadSync() != timing || replay.ReadFrame(slots) != ReplayFrameReadResult.Frame ||
                slots.Any(value => value != default) || replay.ReadFrame(slots) != ReplayFrameReadResult.EndOfFile)
                throw new Exception("Successful layout must be public header, negotiated sync, one confirmed neutral frame.");
        }
        GD.Print("PASS successful delay replay catalog exposes header, sync, confirmed input and EOF in order");
    }

    private static bool Rejected(DesktopNetplaySession peer)
    {
        try
        {
            if (peer.CompleteConnection()) throw new Exception("The peers had incompatible netcode settings.");
            return false;
        }
        catch (InvalidDataException error) when (error.Message.Contains("Netplay.RollbackNetcode", StringComparison.Ordinal))
        {
            return true;
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private async Task Until(Func<bool> ready)
    {
        var clock = Stopwatch.StartNew();
        while (!ready())
        {
            if (clock.ElapsedMilliseconds > 8000) throw new TimeoutException("Desktop replay lifecycle stalled.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }
}
