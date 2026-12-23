using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Authoring;

/// <summary>Compiles independently editable fighters into a private content directory using the legacy loaders.</summary>
public sealed class AuthoredMatchContent : IDisposable
{
    public string Root { get; }
    public MatchSetup Setup { get; }
    public MatchDefinition Definition { get; }

    public AuthoredMatchContent(string originalRoot, MatchSetup source, FighterMovesResource? player1, FighterMovesResource? player2)
    {
        originalRoot = Path.GetFullPath(originalRoot);
        var baseline = source.Load(originalRoot);
        Root = Directory.CreateTempSubdirectory("ikemen-authored-match-").FullName;
        try
        {
            foreach (var (relative, hash) in baseline.AssetHashes)
            {
                if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../", StringComparison.Ordinal))
                    throw new InvalidDataException($"Authored content asset '{relative}' must be inside its game directory.");
                byte[] data = File.ReadAllBytes(Path.Combine(originalRoot, relative));
                if (!Convert.ToHexString(SHA256.HashData(data)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Content changed while compiling '{relative}'.");
                string copy = Path.Combine(Root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.WriteAllBytes(copy, data);
            }
            string Build(string definition, FighterMovesResource? moves, int slot)
            {
                if (moves is null) return definition;
                var package = new CharacterPackageImporter(Root, definition, source.Config, fightDefinition: source.Fight).Reload();
                CharacterDependency Binding(CharacterResourceKind kind, string key) =>
                    package.Dependencies.FirstOrDefault(d => d.Kind == kind && d.Key == key && d.Source == package.Definition) ??
                    throw new InvalidDataException($"{package.Definition}: authoring requires a [Files] {key} binding.");
                var cmd = Binding(CharacterResourceKind.Commands, "cmd");
                var cns = Binding(CharacterResourceKind.States, "st");
                var air = Binding(CharacterResourceKind.Animation, "anim");
                var airBytes = File.ReadAllBytes(Path.Combine(Root, air.Path)).AsSpan();
                if (airBytes.StartsWith(Encoding.UTF8.Preamble)) airBytes = airBytes[Encoding.UTF8.Preamble.Length..];
                var originalAir = Encoding.Latin1.GetString(airBytes);
                var generated = MoveSourceWriter.Compile(moves, originalAir, IndexedSpriteArchive.Load(Root, package));
                string[] lines = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(Root, package.Definition))).Split('\n');
                string folder = Path.GetDirectoryName(package.Definition) ?? "";
                string stem = $"_godot_p{slot}";
                string Emit(string extension, string text, Encoding encoding)
                {
                    string name = stem + "." + extension;
                    var output = Path.Combine(Root, folder, name);
                    using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
                    stream.Write(encoding.GetBytes(text));
                    return name;
                }
                lines[cmd.SourceLine - 1] = cmd.Key + " = " + Emit("cmd", generated.Command, Encoding.UTF8);
                lines[cns.SourceLine - 1] = cns.Key + " = " + Emit("cns", generated.State, Encoding.UTF8);
                lines[air.SourceLine - 1] = air.Key + " = " + Emit("air", generated.Animation, Encoding.Latin1);
                return Path.Combine(folder, Emit("def", string.Join('\n', lines), Encoding.Latin1)).Replace('\\', '/');
            }
            Setup = source with { Player1 = Build(baseline.Setup.Player1, player1, 1), Player2 = Build(baseline.Setup.Player2, player2, 2) };
            Definition = Setup.Load(Root);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
    }
}
