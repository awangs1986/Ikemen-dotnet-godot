using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;
using Ikemen.Godot;
using Ikemen.Samples;

public partial class RollbackHandoffCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var arguments = OS.GetCmdlineUserArgs();
            await Run(arguments[0], arguments[1]);
            GD.Print("PASS Rollback TCP confirmation, UDP handoff and replay phase boundaries");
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
        var hostPlan = Plan("host", 2);
        var guestPlan = Plan("guest", 5);
        int port;
        using (var reserve = new TcpListener(IPAddress.Loopback, 0))
        {
            reserve.Start();
            port = ((IPEndPoint)reserve.LocalEndpoint).Port;
        }

        using (var host = new DesktopNetplaySession(hostPlan, DefaultInputBindings.CreateSource(hostPlan), port, null, 17))
        using (var guest = new DesktopNetplaySession(guestPlan, DefaultInputBindings.CreateSource(guestPlan), port, "127.0.0.1", 0))
        {
            await WaitForBoth(host.CompleteConnection, guest.CompleteConnection);
            RejectEarlyOpen(host);
            await WaitForBoth(() => host.ReadInput(0).HasValue, () => guest.ReadInput(0).HasValue);

            host.Synchronize(34, forRollbackBattle: true);
            guest.Synchronize(0, forRollbackBattle: true);
            RejectEarlyOpen(host);
            await WaitForBoth(host.CompleteSynchronization, guest.CompleteSynchronization);

            var hostBattle = host.OpenRollbackPeer();
            var guestBattle = guest.OpenRollbackPeer();
            if (hostBattle.StartTime != 2 || guestBattle.StartTime != 2)
                throw new InvalidOperationException("The rollback clock must precede its unrecorded TCP sample.");
            RejectEarlyOpen(host);
            await WaitFor(() =>
            {
                hostBattle.Peer.Poll();
                guestBattle.Peer.Poll();
                return hostBattle.Peer.Ready && guestBattle.Peer.Ready &&
                    hostBattle.Peer.RemoteFrameDelay.HasValue && guestBattle.Peer.RemoteFrameDelay.HasValue;
            });
            if (hostBattle.Peer.LocalEndPoint.Port != 7600 ||
                guestBattle.Peer.LocalEndPoint.Port != 7550 ||
                hostBattle.Peer.RemoteFrameDelay != 2 || guestBattle.Peer.RemoteFrameDelay != 2)
                throw new InvalidOperationException("UDP did not preserve the original roles and host-negotiated frame delay.");

            await CheckLateInput(content, output, hostBattle.Peer, guestBattle.Peer);

            host.Synchronize(51);
            guest.Synchronize(0);
            await WaitForBoth(host.CompleteSynchronization, guest.CompleteSynchronization);
            try
            {
                hostBattle.Peer.Poll();
                throw new InvalidOperationException("The old UDP peer remained open after returning to TCP.");
            }
            catch (ObjectDisposedException) { }
            await WaitForBoth(() => host.ReadInput(1).HasValue, () => guest.ReadInput(1).HasValue);
        }

        CheckReplay(hostPlan.ContentRoot);
        CheckReplay(guestPlan.ContentRoot);

        DesktopStartupPlan Plan(string role, int frameDelay)
        {
            string root = Path.Combine(output, role);
            Directory.CreateDirectory(root);
            string config = Path.Combine(root, "handoff.ini");
            File.WriteAllText(config, $"[Netplay]\nRollbackNetcode = 1\nRollback.FrameDelay = {frameDelay}\n");
            return DesktopStartup.Load(content, ["-config", config], persist: false) with { ContentRoot = root };
        }
    }

    private async Task CheckLateInput(string content, string output, RollbackPeer hostPeer, RollbackPeer guestPeer)
    {
        // An authored auto-centering stage makes a fighter correction move the camera inside the prediction window.
        string stage = Path.Combine(output, "prediction-camera.def");
        File.WriteAllText(stage, """
            [Info]
            name = Prediction Camera
            [Camera]
            boundleft = -125
            boundright = 125
            autocenter = 1
            [StageInfo]
            localcoord = 320, 240
            zoffset = 200
            """);
        var definition = MatchDefinition.Load(content, "chars/kfm_zss/kfm_zss.def", "chars/kfm720/kfm720.def",
            stage, "data/fight.def", roundTimeTicks: 240, matchWins: 1);
        var abortReplay = new List<NetplayInputFrame>();
        var host = new DesktopRollbackBattle(hostPeer, NewMatch(), abortReplay.Add);
        var guest = new DesktopRollbackBattle(guestPeer, NewMatch());
        using var view = new SpriteDuelPresentation(this, content, definition, host.Match, displayHud: false,
            stageStartup: DesktopStartup.Load(content, [], persist: false));
        var firstSprite = (Sprite2D)FindChild("Fighter1", recursive: true, owned: false);
        var secondSprite = (Sprite2D)FindChild("Fighter2", recursive: true, owned: false);
        var cameraLayer = (Node2D)firstSprite.GetParent();
        var hostConfirmed = new List<ConfirmedRollbackFrame>();
        var guestConfirmed = new List<ConfirmedRollbackFrame>();
        var drawn = new List<(CombatFrame Frame, Vector2 First, Vector2 Second, Vector2 Camera)>();

        // Let the host move before the other controller's first physical sample exists.
        for (int i = 0; i < 6; i++) host.Advance(MoveRight, Simulate, Commit, Draw);
        if (hostPeer.LastLocalFrame < 7 || hostConfirmed.Count != 0)
            throw new InvalidOperationException("The replay and effects must wait for the other player's input.");
        if (drawn.Count != 6 || !firstSprite.Visible || drawn[^1].First.X <= drawn[0].First.X ||
            drawn[^1].Frame.Player1.Position.X <= drawn[0].Frame.Player1.Position.X)
            throw new InvalidOperationException("The predicted fighter must move on screen before any inputs are confirmed.");

        var predicted = drawn[^1];
        if (predicted.Frame.Player2.Position != drawn[0].Frame.Player2.Position)
            throw new InvalidOperationException("The remote fighter must stay at its predicted neutral position.");

        await WaitFor(() =>
        {
            guest.Advance(MoveRight, Simulate, guestConfirmed.Add);
            host.Advance(MoveRight, Simulate, Commit, Draw);
            return hostConfirmed.Count >= 12 && guestConfirmed.Count >= 12;
        });

        var baseline = NewMatch();
        bool drewCorrection = false;
        for (int i = 0; i < 12; i++)
        {
            var expected = i < 2 ? InputBits.None : InputBits.Right;
            var direct = baseline.Advance(new(i, expected, expected));
            Check(hostConfirmed[i]);
            Check(guestConfirmed[i]);

            if (direct.Combat is { } exact && exact.Tick >= predicted.Frame.Tick &&
                exact.Player2.Position != predicted.Frame.Player2.Position)
                drewCorrection |= drawn.Any(sample => sample.Frame.Tick == exact.Tick &&
                    sample.Frame.Player1.Position == exact.Player1.Position && sample.Frame.Player2.Position == exact.Player2.Position &&
                    sample.Frame.ViewLeft == exact.ViewLeft && sample.Frame.ViewRight == exact.ViewRight &&
                    sample.Second.X > predicted.Second.X && sample.Camera.X != predicted.Camera.X);

            void Check(ConfirmedRollbackFrame frame)
            {
                if (frame.Input.Tick != i || frame.Input.ForSlot(2).Buttons != expected ||
                    frame.Outcome.Combat?.Input.Player2 != expected || frame.Outcome.Checksum != direct.Checksum)
                    throw new InvalidOperationException($"Frame {i} was published without replaying the corrected input.");
            }
        }
        if (!drewCorrection)
            throw new InvalidOperationException("The display did not take the corrected fighter and camera positions.");

        GD.Print("PASS Predicted sprites move without confirmed input and the late input corrects the sprite and camera.");

        // The last held remote direction must stop in the partial replay when that peer disconnects.
        for (int i = 0; i < 6; i++) host.Advance(MoveRight, Simulate, Commit, Draw);
        int lastRemote = hostPeer.LastRemoteFrame;
        int confirmedAtDisconnect = hostConfirmed.Count;
        guestPeer.Disconnect();
        await WaitFor(() =>
        {
            try { host.Advance(MoveRight, Simulate, Commit, Draw); }
            catch (RollbackPeerDisconnectedException failure)
            {
                if (failure.Player != 2) throw new InvalidOperationException("The warning must identify the remote player.");
                return true;
            }
            return false;
        });
        if (abortReplay.Count <= 1 || abortReplay[0].Tick != confirmedAtDisconnect ||
            hostConfirmed.Count != confirmedAtDisconnect || abortReplay[^1].Tick <= lastRemote ||
            abortReplay.Where(frame => frame.Tick > lastRemote).Any(frame => frame.ForSlot(2).Buttons != InputBits.None) ||
            abortReplay.Any(frame => frame.ForSlot(1).Buttons != InputBits.Right))
            throw new InvalidOperationException("A disconnect must save the partial inputs with a neutral remote tail.");

        int savedInputs = abortReplay.Count;
        try { host.Advance(MoveRight, Simulate, Commit, Draw); }
        catch (RollbackPeerDisconnectedException) { }
        if (abortReplay.Count != savedInputs)
            throw new InvalidOperationException("A repeated failure must leave the saved partial replay unchanged.");

        var dialogs = new ScreenpackVideoDialogs(DesktopStartup.Load(content, [], persist: false));
        if (dialogs.RollbackPeerDisconnected(2).Text != "Player 2 disconnected." ||
            !dialogs.RollbackDesync().Text.StartsWith("Desync error.", StringComparison.Ordinal))
            throw new InvalidOperationException("Rollback errors must use the original motif messages.");
        GD.Print("PASS A rollback disconnect saves its neutralized replay tail and preserves the authored warning.");

        void Commit(ConfirmedRollbackFrame frame)
        {
            hostConfirmed.Add(frame);
            view.CommitRollback(frame.Outcome.Combat, frame.Outcome.Announcements, frame.Opening, frame.PostMatch);
        }

        void Draw(CombatFrame frame)
        {
            view.PresentRollbackWorld(frame);
            drawn.Add((frame, firstSprite.Position, secondSprite.Position, cameraLayer.Position));
        }

        RollbackMatch NewMatch() => new(definition.Start(783), 60);
        static ReplayControllerInput MoveRight() => new(InputBits.Right, default);
        static (RollbackMatchFrame, bool) Simulate(RollbackMatch match, NetplayInputFrame frame, bool settlement) =>
            (match.Advance(DesktopNetplaySession.ToCombatInput(frame, frame.Tick)), false);
    }

    private static void RejectEarlyOpen(DesktopNetplaySession session)
    {
        bool rejected = false;
        try { session.OpenRollbackPeer(); }
        catch (InvalidOperationException) { rejected = true; }
        if (!rejected) throw new InvalidOperationException("UDP opened outside its one confirmed battle handoff.");
    }

    private Task WaitForBoth(Func<bool> host, Func<bool> guest)
    {
        bool hostDone = false, guestDone = false;
        return WaitFor(() =>
        {
            hostDone = hostDone || host();
            guestDone = guestDone || guest();
            return hostDone && guestDone;
        });
    }

    private async Task WaitFor(Func<bool> ready)
    {
        long deadline = System.Environment.TickCount64 + 5000;
        while (System.Environment.TickCount64 < deadline)
        {
            if (ready()) return;
            await ToSignal(GetTree().CreateTimer(0.002), SceneTreeTimer.SignalName.Timeout);
        }
        throw new TimeoutException("The peers did not finish the same network phase.");
    }

    private static void CheckReplay(string root)
    {
        using var stream = File.OpenRead(Directory.EnumerateFiles(Path.Combine(root, "save", "replays"), "*.replay").Single());
        var replay = new PublicReplayReader(stream);
        var inputs = new ReplayControllerInput[ReplayControllerInput.ControllerCount];
        if (replay.ReadSync().PreMatchTime != 17 || replay.ReadFrame(inputs) != ReplayFrameReadResult.Frame ||
            replay.ReadFrame(inputs) != ReplayFrameReadResult.SyncMarker || replay.ReadSync().PreMatchTime != 34 ||
            replay.ReadFrame(inputs) != ReplayFrameReadResult.SyncMarker || replay.ReadSync().PreMatchTime != 51 ||
            replay.ReadFrame(inputs) != ReplayFrameReadResult.Frame || replay.ReadFrame(inputs) != ReplayFrameReadResult.EndOfFile)
            throw new InvalidOperationException("The TCP synchronization samples entered the public replay.");
    }
}
