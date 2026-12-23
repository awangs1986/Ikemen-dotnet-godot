// Native counterparts to Ikemen GO 81c6da71 external/script/main.lua:262-290,
// 969-1015, 1098-1130 and 3986-4006. See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

/// <summary>A game's compiled replacements for legacy identifiers. No content is executed or loaded as code.</summary>
public sealed class DesktopNativeModules
{
    private readonly Dictionary<string, (string Path, Action<DesktopModuleSession> Start)> modules =
        new(StringComparer.Ordinal);

    /// <summary>Use the old content-relative filename. A new startup runs the initializer again.</summary>
    public void Register(string identifier, Action<DesktopModuleSession> start)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        ArgumentNullException.ThrowIfNull(start);
        string path = NormalizePath(identifier);
        string key = RequireName(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        modules.Add(key, (path, start));
    }

    /// <summary>Bind to the stock frontend, not to diagnostic scripts or unrelated game modes.</summary>
    public DesktopStartupPlan Bind(DesktopStartupPlan startup)
    {
        ArgumentNullException.ThrowIfNull(startup);
        // The storyboard and plain Quick VS dispatches exit before the external module block.
        if (startup.LaunchMode == DesktopLaunchMode.Storyboard ||
            (startup.LaunchMode == DesktopLaunchMode.QuickVersus && !startup.CommandLine.ContainsKey("-loadmotif")))
            return startup with { NativeModules = null };
        var catalog = new Dictionary<string, (string Path, Action<DesktopModuleSession> Start)>(modules, StringComparer.Ordinal);
        return startup with { NativeModules = new(() => Load(startup, catalog)) };
    }

    private static DesktopModuleSession Load(DesktopStartupPlan startup,
        Dictionary<string, (string Path, Action<DesktopModuleSession> Start)> catalog)
    {
        // The catalog and require cache belong to this one startup. A callback may
        // request a dependency after the initial list has finished loading.
        var required = new Dictionary<string, bool>(StringComparer.Ordinal);
        string? initializing = null;
        var session = new DesktopModuleSession(startup, (owner, path) =>
            LoadOnce(owner, path, initializing is null ? "a native module callback" : $"module '{initializing}'"));
        // The compiled catalog is the virtual external/mods tree, also in exports with no Lua files.
        // Walk subdirectories in component order, not in assembly registration order.
        foreach (string path in catalog.Values.Select(entry => entry.Path)
            .Where(path => path.StartsWith("external/mods/", StringComparison.Ordinal)
                && path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(path).StartsWith('-'))
            .OrderBy(path => path.Replace('/', '\0'), StringComparer.Ordinal))
            Require(path, "external/mods");

        // gameOption('Common.Modules') names one exact map entry; Modules2 is a distinct list.
        string configured = startup.Configuration.GetValue("Common", "Modules").Trim();
        if (configured.Length > 0)
            foreach (string path in configured.Split(',', StringSplitOptions.TrimEntries))
                Require(path, $"[Common] Modules in '{startup.ConfigPath}'");

        string motif = startup.Motif.GetValue(startup.Language + ".Files", "module");
        if (motif.Length == 0) motif = startup.Motif.GetValue("Files", "module");
        if (motif.Length > 0)
        {
            // The original lookup:"def,,data/" is against module files, not the host's assemblies.
            string folder = Path.GetDirectoryName(startup.MotifPath)?.Replace('\\', '/') ?? "";
            string relative = new[] { folder + "/" + motif, motif, "data/" + motif }
                .FirstOrDefault(candidate => catalog.ContainsKey(RequireName(candidate))) ?? motif;
            Require(relative, $"[Files] module in '{startup.MotifPath}'");
        }
        return session;

        void Require(string path, string source)
        {
            Console.WriteLine("Loading module: " + path);
            LoadOnce(session, path, source);
        }

        void LoadOnce(DesktopModuleSession owner, string path, string source)
        {
            string key = RequireName(path);
            if (required.TryGetValue(key, out bool loaded))
            {
                if (loaded) return;
                throw new UnknownDesktopModuleException($"loop or previous error loading module: {key} requested by {source}.");
            }
            if (!catalog.TryGetValue(key, out var entry))
                throw new UnknownDesktopModuleException(path, source);

            // A missing name remains retryable. A failed initializer leaves the
            // same sentinel as an in-progress one, like the original require.
            required.Add(key, false);
            string? previous = initializing;
            initializing = entry.Path;
            try
            {
                entry.Start(owner);
                required[key] = true;
            }
            finally { initializing = previous; }
        }
    }

    private static string NormalizePath(string value) =>
        string.Join("/", value.TrimStart().Replace('\\', '/').TrimStart('.', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries));

    private static string RequireName(string identifier)
    {
        string path = NormalizePath(identifier);
        int dot = path.LastIndexOf('.');
        if (dot > path.LastIndexOf('/') && dot < path.Length - 1) path = path[..dot];
        return path.Replace('/', '.');
    }
}

public sealed class UnknownDesktopModuleException : InvalidOperationException
{
    public UnknownDesktopModuleException(string identifier, string source)
        : base($"No native module is registered for '{identifier}' selected by {source}.") { }
    internal UnknownDesktopModuleException(string message) : base(message) { }
    public const int ExitStatus = 2;
}

/// <summary>One startup's hooks. Register per-run state inside a module initializer, not a static field.</summary>
public sealed class DesktopModuleSession
{
    private readonly Action<DesktopModuleSession, string> require;
    internal DesktopModuleSession(DesktopStartupPlan startup, Action<DesktopModuleSession, string> require)
    {
        Startup = startup;
        this.require = require;
    }

    /// <summary>Initialize a compiled dependency once for this startup. Use its registered
    /// content-relative identifier, not a CLR assembly or a script to load from disk.
    /// Only call from synchronous startup or hooks for this session; this is not thread-safe.</summary>
    public void RequireModule(string identifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        require(this, identifier);
    }

    public DesktopStartupPlan Startup { get; }
    public DesktopModuleHooks<DesktopCommandLinePlayer> CommandLinePlayer { get; } = new();
    public DesktopModuleHooks<DesktopCommandLineMatch> CommandLine { get; } = new();
}

/// <summary>Named callbacks for one hook list. Replacing a name preserves its original position.</summary>
public sealed class DesktopModuleHooks<T>
{
    private readonly Dictionary<string, Action<T>?> callbacks = new(StringComparer.Ordinal);
    private readonly List<string> names = [];

    public void Add(string name, Action<T> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (!callbacks.ContainsKey(name)) names.Add(name);
        callbacks[name] = callback;
    }

    public void Stop(string name)
    {
        if (callbacks.ContainsKey(name)) callbacks[name] = null;
    }

    internal void Run(T value)
    {
        // A preceding callback may replace or stop a later callback during dispatch.
        for (int i = 0; i < names.Count; i++) callbacks[names[i]]?.Invoke(value);
    }
}

/// <summary>Player hooks run after CLI defaults, palette reservation and explicit overrides.</summary>
public sealed class DesktopCommandLinePlayer
{
    internal DesktopCommandLinePlayer(int number, string character, QuickVersusPlayer settings,
        IReadOnlyDictionary<string, string> flags, FighterStartingStats overrides)
    {
        Number = number;
        Character = character;
        Settings = settings;
        Flags = flags;
        Overrides = overrides;
    }

    public int Number { get; }
    public int Side => (Number - 1) % 2 + 1;
    public string Character { get; }
    public QuickVersusPlayer Settings { get; }
    public IReadOnlyDictionary<string, string> Flags { get; }
    public FighterStartingStats Overrides { get; set; }
}

/// <summary>The command-line callback sees the selection after player overrides have been folded into load parameters.</summary>
public sealed record DesktopCommandLineMatch(IReadOnlyList<DesktopCommandLinePlayer> Players,
    IReadOnlyDictionary<string, string> Flags, TeamMode FirstMode, TeamMode SecondMode)
{
    /// <summary>Compiled counterpart of a module wrapping game() and reading its finalized match.
    /// Only a normally settled offline Quick VS returns a result, never a restart or early quit.</summary>
    public event Action<DesktopCommandLineResult>? Completed;

    private bool delivered;

    internal void Deliver(FightingMatch battle)
    {
        if (delivered || !battle.Complete) return;
        delivered = true; // Guard even if a callback resubscribes or reenters the host.
        if (Completed is not { } notify) return;
        Completed = null;
        var (winner, wins) = battle.ReadRoundResult();
        notify(new(winner, wins.Player1, wins.Player2));
    }
}

// src/script.go game() returns a one-based winner (zero for a draw); getGameStats().Matches[n].Wins
// contains the round tallies, not the session's consecutive match wins or the final round's WinSide.
public readonly record struct DesktopCommandLineResult(int Winner, int Player1Wins, int Player2Wins);
