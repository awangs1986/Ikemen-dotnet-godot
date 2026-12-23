// Test-only port of the three command-line modules. To exercise the real Godot composition
// root, link this file plus DesktopGame.NativeModules.cs.txt (as .cs) into a separate test build.
using System;
using System.Linq;
using Ikemen.Core;

internal static class NativeModuleFixture
{
    internal const string SystemId = "external/entry51.lua";

    internal static void RegisterSystem<T>(DesktopGameModes<T> modes, Func<DesktopStartupPlan, T> openMain, Action<string> emit)
    {
        modes.Register(SystemId, plan =>
        {
            string Flag(string name) => plan.CommandLine.TryGetValue(name, out string? value) ? value : "";
            emit($"SYS51:{Flag("-p1")}:{Flag("-p2")}:{Flag("-time")}");
            return openMain(plan);
        });
    }

    internal static void Register(DesktopNativeModules modules, Action<string> emit)
    {
        // Deliberately register in another order. The frontend, not the caller, determines precedence.
        modules.Register("external/03-motif.lua", session =>
        {
            emit("MOD51:load:motif");
            if (session.Startup.CommandLine.TryGetValue("-fold51", out var fold))
            {
                var rows = new System.Collections.Generic.List<DesktopCommandLinePlayer>();
                session.CommandLinePlayer.Add("selected", player =>
                {
                    rows.Add(player);
                    if (fold == "own") WriteLife(player);
                    if (fold == "both" && rows.Count == 2)
                        foreach (var row in rows) WriteLife(row);
                });
                session.CommandLine.Stop("cancelled");
                session.CommandLine.Add("read", args =>
                {
                    foreach (var row in args.Players.OrderBy(p => p.Number))
                    {
                        emit($"FOLD51:{row.Number}:{row.Overrides.Life ?? -1}");
                        if (fold == "late") row.Overrides = row.Overrides with { Life = row.Number == 1 ? 19 : 29 };
                    }
                    rows.Clear();
                });
                return;

                static void WriteLife(DesktopCommandLinePlayer row) =>
                    row.Overrides = row.Overrides with { Life = row.Number == 1 ? 71 : 82 };
            }
            session.CommandLinePlayer.Add("selected", player =>
            {
                var settings = player.Settings;
                emit(FormattableString.Invariant($"MOD51:player:motif:{player.Number}:{player.Side}:{settings.Palette}:{settings.AiLevel}:{settings.Input}"));
                if (player.Number == 1) player.Overrides = player.Overrides with { Life = 73 };
            });
            session.CommandLine.Stop("cancelled");
            session.CommandLine.Add("read", args =>
            {
                emit($"MOD51:aggregate:{args.Players.Count}:{args.Flags["-p1"]}:{args.Flags["-p2"]}");
                args.Completed += result =>
                    emit($"RESULT51:{result.Winner}:{result.Player1Wins}:{result.Player2Wins}");
            });
        });
        modules.Register("external/mods/-hidden.lua", _ => emit("MOD51:load:hidden"));
        modules.Register("external/02-config.lua", session =>
        {
            emit("MOD51:load:config");
            session.CommandLinePlayer.Add("selected", _ => emit("MOD51:player:config"));
        });
        modules.Register("external/mods/01-auto.lua", session =>
        {
            emit("MOD51:load:auto");
            session.CommandLinePlayer.Add("selected", _ => emit("MOD51:player:auto"));
            session.CommandLine.Add("cancelled", _ => emit("MOD51:aggregate:cancelled"));
        });
    }
}
