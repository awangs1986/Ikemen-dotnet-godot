// The timeout, charge and AI fixtures have one eligible command; the ingress fixture has three.
// Inheriting the robot's movement triggers would reference names not declared
// by their private CMD. Do not add dummy commands: that changes CPU selection.
internal static class SingleCommandFixture
{
    internal static string DetachUnusedMoves(string game, string actor, string prefix)
    {
        string path = Path.Combine(game, actor);
        string folder = Path.GetDirectoryName(path)!;
        string def = File.ReadAllText(path);
        foreach (string name in new[] { "body.cns", "guard.cns", "moves.cns" })
        {
            string source = File.ReadAllText(Path.Combine(folder, name));
            string isolated = source.Replace("Command = \"holdfwd\"", "0")
                .Replace("Command = \"holdback\"", "0")
                .Replace("Command != \"holdback\"", "1")
                .Replace("Command = \"qcf_x\"", "0");
            if (source == isolated || !def.Contains("= " + name, StringComparison.Ordinal))
                throw new InvalidOperationException($"Unexpected duel fixture: {actor}/{name}");
            string copy = prefix + "-" + name;
            File.WriteAllText(Path.Combine(folder, copy), isolated);
            def = def.Replace("= " + name, "= " + copy);
        }
        return def;
    }
}
