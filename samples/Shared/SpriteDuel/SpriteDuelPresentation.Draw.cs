using System;
using Godot;
using Ikemen.Core.Combat;

namespace Ikemen.Samples;

internal sealed partial class SpriteDuelPresentation
{
    private static readonly Color Amber = new("ffc07c"), Ice = new("82e0d5");
    private static readonly Color Ink = new("e9e8db"), Muted = new("a8b8bd");

    private void DrawStageFill() =>
        canvas.DrawRect(new Rect2(Vector2.Zero, CanvasSize), startup is null ? new Color("19262d") : Colors.Black);

    private void DrawIntroShutter()
    {
        if (shown is not { ShutterRemaining: > 0 } frame || definition.Timing.ShutterTime == 0) return;
        var size = CanvasSize;
        int duration = definition.Timing.ShutterTime;
        int progress = Math.Min(duration * 2 - frame.ShutterRemaining, frame.ShutterRemaining);
        int half = ((int)size.Y + 1) / 2;
        int height = (int)((long)progress * half / duration);
        var channels = definition.Timing.ShutterColor;
        var color = Color.Color8((byte)channels.Red, (byte)channels.Green, (byte)channels.Blue);
        introShutter.DrawRect(new(0, 0, size.X, height), color);
        introShutter.DrawRect(new(0, size.Y - height, size.X, height), color);
    }

    private void DrawStage()
    {
        var size = CanvasSize;
        float ground = layer.Position.Y;
        if (shown is not { } frame || stageBackground is not { } background) return;
        float unit = layer.Scale.X, horizon = 90;
        var grid = new Color("2b4148");
        for (float x = MathF.Ceiling(frame.ViewLeft / 20) * 20; x <= frame.ViewRight; x += 20)
        {
            float px = layer.Position.X + x * unit;
            background.DrawLine(new(px, horizon), new(px, ground), grid);
        }
        for (float y = ground - 20 * unit; y > horizon; y -= 20 * unit)
            background.DrawLine(new(0, y), new(size.X, y), grid);
        background.DrawRect(new Rect2(0, ground, size.X, size.Y - ground), new Color("233338"));
        background.DrawLine(new(0, ground), new(size.X, ground), new Color("819592"), 2);
        foreach (var (player, _) in presentedFighters)
        {
            float x = layer.Position.X + player.Position.X * player.StageScale * unit;
            background.DrawEllipse(new Vector2(x, ground), 12 * unit, 2 * unit, new Color(0.04f, .07f, .08f, .68f));
        }
    }

    private void Label(Vector2 at, string text, int height, Color color, bool center = false)
    {
        if (center) at.X -= ThemeDB.FallbackFont.GetStringSize(text, fontSize: height).X / 2;
        hud.DrawString(ThemeDB.FallbackFont, at, text, HorizontalAlignment.Left, -1, height, color);
    }

    private void FighterHud(FighterFrame f, int wins, float width, bool right)
    {
        float x = right ? CanvasSize.X - 28 - width : 28;
        var accent = right ? Ice : Amber;
        string text = f.HideLifeBar ? $"P{f.Slot}" : $"P{f.Slot}    {f.Life} / {f.MaximumLife}";
        Label(new(x + (right ? width - ThemeDB.FallbackFont.GetStringSize(text, fontSize: 17).X : 0), 32),
            text, 17, accent);
        if (!f.HideLifeBar)
        {
            hud.DrawRect(new Rect2(x, 41, width, 15), new Color("3c4347"));
            float health = width * Math.Clamp(f.Life / (float)Math.Max(1, f.MaximumLife), 0, 1);
            hud.DrawRect(new Rect2(right ? x : x + width - health, 41, health, 15), accent);
        }
        if (authoredWinIcons is null)
        {
            for (int i = 0; i < Math.Min(9, Math.Max(1, definition.Setup.MatchWins ?? 1)); i++)
                hud.DrawCircle(new(x + (right ? width - 5 - 17 * i : 5 + 17 * i), 70), 4.5f,
                    i < wins ? accent : new Color("4d6065"));
        }
        float footX = layer.Position.X + f.Position.X * f.StageScale * layer.Scale.X;
        Label(new(footX, layer.Position.Y + 26), $"P{f.Slot}", 15, accent, true);
    }

    private void DrawHud()
    {
        if (startup is not null || confirmed is not { } frame) return;
        var size = CanvasSize;
        if (!showHud)
        {
            Label(new(size.X - 105, 28), "Demo Mode", 16, Ink);
            return;
        }
        float center = size.X / 2;
        if (authoredLifeBars?.HasLifeBarArtwork != true && !frame.HideBars)
        {
            float width = Math.Max(30, center - 95);
            hud.DrawRect(new Rect2(0, 0, size.X, 88), new Color("152128"));
            FighterHud(frame.Player1, frame.Round.FirstWins, width, false);
            FighterHud(frame.Player2, frame.Round.SecondWins, width, true);
        }
        if (!frame.HideBars && showTimer && authoredTime is null)
        {
            if (!frame.HideCountdown)
            {
                int perCount = Math.Max(1, definition.Timing.FramesPerCount);
                string clock = frame.Time < 0 ? "∞" : (((long)frame.Time + perCount - 1) / perCount).ToString("00");
                Label(new(center, 49), clock, 36, Ink, true);
            }
            Label(new(center, 71), $"第 {frame.Round.Number} 回合", 14, Muted, true);
        }
        if (authoredRound is null && frame.Round.Finish != RoundFinish.Pending)
        {
            string result = frame.Round.Finish switch
            {
                RoundFinish.Knockout => "K.O.", RoundFinish.DoubleKnockout => "DOUBLE K.O.",
                RoundFinish.Time => "时间到", _ => "平局"
            };
            Label(new(center, size.Y * .30f), result, 47, Ink, true);
            string winner = frame.Round.Winner < 0 ? "双方平局" : $"P{frame.Round.Winner + 1} 赢得本回合";
            Label(new(center, size.Y * .30f + 27), winner, 18, Muted, true);
        }
        string help = match.Complete ? finished : controls;
        if (help.Length != 0) Label(new(center, size.Y - 24), help, 16, Ink, true);
    }
}
