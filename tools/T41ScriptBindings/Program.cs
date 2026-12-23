// Read-only audit of production expression bindings. Compile the same ZSS PrintToConsole
// arguments; use actual compiled delegates and portable sequence points, not token greps.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ikemen.Core.Combat;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

if (args.Length != 3) throw new ArgumentException("RouteBind GAME SOURCE_ROOT OUT.json");
var assembly = typeof(MatchDefinition).Assembly;
string dll = assembly.Location;
string pdb = Path.ChangeExtension(dll, ".pdb");
using var image = new PEReader(File.OpenRead(dll));
var code = image.ReadDebugDirectory().Single(entry => entry.Type == DebugDirectoryEntryType.CodeView);
using var provider = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(pdb));
var reader = provider.GetMetadataReader();
var id = new BlobContentId(reader.DebugMetadataHeader!.Id);
if (id.Guid != image.ReadCodeViewDebugDirectoryData(code).Guid || id.Stamp != code.Stamp)
    throw new InvalidDataException("Debug information does not match compiled assembly");
const string actor = "chars/hit-confirm/fighter.def";
var match = MatchDefinition.Load(args[0], actor, actor, "stages/hit-confirm.def",
    "reference/fight.def", "reference/config.ini");
const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
object Property(object value, string name) => value.GetType().GetProperty(name, flags)!.GetValue(value)!;
object owner = Property(Property(match, "First"), "Program");
var spawn = owner.GetType().GetMethod("NewExpressionCompiler", flags)!;
var compile = spawn.ReturnType.GetMethod("CompileArguments", flags)!;
var sources = new SortedDictionary<string, string>();
var documents = new Dictionary<string, SyntaxTree>();
var sites = new Dictionary<int, object>();
var operations = new SortedSet<string>();
var map = new List<object>();

string Digest(string name) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(name))).ToLowerInvariant();

void Register(MethodInfo method)
{
    int token = method.MetadataToken;
    if (method.Module != assembly.ManifestModule) throw new InvalidOperationException(method.Name);
    if (sites.ContainsKey(token)) return;
    var handle = (MethodDefinitionHandle)MetadataTokens.Handle(token);
    var debug = reader.GetMethodDebugInformation(handle);
    var points = debug.GetSequencePoints().Where(p => !p.IsHidden).ToArray();
    if (points.Length == 0 || points.Select(x => x.Document).Distinct().Count() != 1)
        throw new InvalidDataException($"Missing or ambiguous source for {method.Name}");
    var document = reader.GetDocument(points[0].Document);
    string source = reader.GetString(document.Name).Replace('\\', '/');
    const string prefix = "src/Ikemen.Core/";
    int offset = source.LastIndexOf(prefix, StringComparison.Ordinal);
    if (offset < 0 || source[offset..].Split('/').Contains("..")) throw new InvalidDataException("Unknown document");
    string name = source[offset..];
    if (!sources.ContainsKey(name))
    {
        var digest = Digest(Path.Combine(args[1], name));
        if (digest != Convert.ToHexString(reader.GetBlobBytes(document.Hash)).ToLowerInvariant())
            throw new InvalidDataException($"Different source: {name}");
        sources.Add(name, digest);
        documents.Add(name, CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(args[1], name))));
    }
    // Identify the exact expression in multi-arm lines. Count actual parameter use,
    // not appearances inside comments, string literals or a different switch arm.
    var tree = documents[name];
    var at = tree.GetText().Lines.GetPosition(new LinePosition(points[0].StartLine - 1, points[0].StartColumn - 1));
    var node = tree.GetRoot().FindToken(at).Parent!.AncestorsAndSelf().First(x =>
        x is LambdaExpressionSyntax or LocalFunctionStatementSyntax or MethodDeclarationSyntax);
    var (parameters, body) = Body(node);
    var reads = body.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.ValueText)
        .Where(parameters.Contains).Distinct().Order().ToArray();
    sites.Add(token, new
    {
        source = name, method = method.Name,
        start = points.Min(p => p.StartLine), end = points.Max(p => p.EndLine),
        column = points[0].StartColumn, reads,
        constantReview = reads.Length == 0 ? body.ToString() : null,
    });
}

static (string[] Names, SyntaxNode Body) Body(SyntaxNode node)
{
    static string[] Names(ParameterListSyntax args) => args.Parameters.Select(p => p.Identifier.ValueText).ToArray();
    return node switch
    {
        SimpleLambdaExpressionSyntax lambda => ([lambda.Parameter.Identifier.ValueText], lambda.Body),
        ParenthesizedLambdaExpressionSyntax lambda => (Names(lambda.ParameterList), lambda.Body),
        LocalFunctionStatementSyntax local => (Names(local.ParameterList), (SyntaxNode?)local.Body ?? local.ExpressionBody!.Expression),
        MethodDeclarationSyntax method => (Names(method.ParameterList), (SyntaxNode?)method.Body ?? method.ExpressionBody!.Expression),
        _ => throw new InvalidDataException("Unknown delegate body")
    };
}

SortedSet<int> Delegates(Delegate root)
{
    var bound = new SortedSet<int>();
    var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
    void Visit(object? value)
    {
        if (value is null || !seen.Add(value)) return;
        if (value is Delegate d)
        {
            // Math.Exp etc. are BCL operations; a CLR metadata token is scoped to its module.
            if (d.Method.DeclaringType == typeof(Math) || d.Method.DeclaringType == typeof(MathF))
            {
                operations.Add(d.Method.DeclaringType.Name + "." + d.Method.Name);
                return;
            }
            Register(d.Method);
            bound.Add(d.Method.MetadataToken);
            Visit(d.Target);
        }
        else if (value is Delegate[] array)
        {
            foreach (var item in array) Visit(item);
        }
        else if (value.GetType().Module == assembly.ManifestModule &&
                 value.GetType().Name.Contains("DisplayClass", StringComparison.Ordinal))
        {
            foreach (var f in value.GetType().GetFields(flags)) Visit(f.GetValue(value));
        }
    }
    Visit(root);
    return bound;
}

string path = Path.Combine(args[0], "chars/hit-confirm/combined.zss");
foreach (string line in File.ReadLines(path))
{
    var marker = Regex.Match(line, @"R41:(\d+)\|%T\|%v""; params: (.*); \}$");
    if (!marker.Success) continue;
    int index = int.Parse(marker.Groups[1].Value);
    if (index != map.Count) throw new InvalidDataException("Duplicate or missing script index");
    object compiler = spawn.Invoke(owner, [marker.Groups[2].Value, null, false, false])!;
    var expressions = (Delegate[])compile.Invoke(compiler, null)!;
    if (expressions.Length != 2) throw new InvalidOperationException($"Expected a type/value pair: {index}");
    var tokens = Delegates(expressions[0]);
    if (tokens.Count < 2 || !tokens.SetEquals(Delegates(expressions[1])))
        throw new InvalidOperationException($"Missing or mismatched type/value binding: {index}");
    map.Add(new { index, tokens });
}
if (map.Count != 941) throw new InvalidDataException("Wrong read count");
var report = new { dll = Digest(dll), pdb = Digest(pdb), script = Digest(path), sources, sites, operations, map };
File.WriteAllText(args[2], JsonSerializer.Serialize(report));
Console.WriteLine($"{map.Count} paired script bindings; {sites.Count} delegate bodies; {sources.Count} verified source files");
