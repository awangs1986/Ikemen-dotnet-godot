using Ikemen.Core.Animation;
using Ikemen.Core.Content;
using System.Numerics;

string root = args.Single();
var package = new CharacterPackageImporter(root, "chars/reference-walker/reference-walker.def",
    "reference/config.ini").Reload();
var actions = AirActionTable.Load(root, package);
var walking = actions[20];
if (!walking.Elements.Select(e => e.Duration).SequenceEqual(new[] { 2, 3, 4 })
    || walking.Elements[1].OffsetX != 2 || walking.Elements[1].SourceLine != 14
    || !walking.Elements[1].HurtBoxes.SequenceEqual(new[] { new AirBox(-10, -22, 10, 0) }))
    throw new Exception("Reference Walker must retain each AIR element, its source and its default hurt box.");
Console.WriteLine("Character package AIR definitions and source lines passed.");

var first = walking.CreateCursor();
var second = walking.CreateCursor();
first.Advance();
first.Advance();
if (first.Presented.ElementIndex != 0 || first.Presented.ElementTime != 1 ||
    first.State.ElementIndex != 1 || first.State.ElementTime != 0 ||
    second.State.ElementIndex != 0 || second.State.ElementTime != 0)
    throw new Exception("At the two-tick boundary the first fighter draws the old element while the second has not moved.");
Console.WriteLine("Independent cursors and the two-tick phase boundary passed.");

const string poseFixture = """
    [Begin Action 600]
    LoopStart
    Interpolate Angle
    1,0,0,0,2, , ,1,1,10
    Interpolate Blend
    1,1,0,0,2, ,AS128D64,1,1,50
    """;
var poseCursor = AirActionTable.Read("visual.air", System.Text.Encoding.ASCII.GetBytes(poseFixture))[600].CreateCursor();
poseCursor.Advance();
poseCursor.Advance();
if (poseCursor.Presented.GetVisualPose().Display != (AirDisplay.Default with { Angle = 10 }))
    throw new Exception("An opaque AIR element must retain its own blend and alpha during interpolation.");
poseCursor.Advance();
poseCursor.Advance();
if (poseCursor.Presented.GetVisualPose().Display != new AirDisplay(Vector2.One, 30, AirBlend.Add, 128, 64) ||
    poseCursor.Presented.ElementIndex != 1 || poseCursor.State.ElementIndex != 0)
    throw new Exception("The last presented element must interpolate toward LoopStart while advancing its logical cursor normally.");
Console.WriteLine("AIR paint and angle follow the presented element across a loop.");

const string legacyNumbers = """
    [Begin Action 701]
    1,0,0,0,1,,,-1.25e-1,2.5e-1,-1.2e-2
    1,1,0,0,1,,,1e+1,2E+0,0x1.8p1
    1,2,0,0,1,,,NaN,+Inf,1_2
    1,3,0,0,1,,,oops,1.75x,2.5oops
    """;
var numericFrames = AirActionTable.Read("numbers.air",
    System.Text.Encoding.ASCII.GetBytes(legacyNumbers))[701].Elements;
if (!numericFrames.Select(f => (f.Display.Scale, f.Display.Angle)).SequenceEqual(new[]
    {
        (new Vector2(-12.5f, 0.25f), -120f),
        (new Vector2(10, 2), 0f),
        (Vector2.Zero, 1f),
        (Vector2.One, 0f)
    }))
    throw new Exception("AIR optional numbers must use the pinned compatibility rules, including malformed defaults.");
Console.WriteLine("AIR optional numeric dialect and malformed defaults passed.");

const string copies = """
    [Begin Action 10]
    Copy Action 14
    7,7,0,0,10
    [Begin Action 11]
    [Begin Action 12]
    [Begin Action 13]
    Clsn1Default: 1
    Clsn1[0] = 6,4,-3,-5
    1,0,2,3,2
    LoopStart
    Interpolate Offset
    1,1,8,3,3,,AS10D35
    [Begin Action 14]
    Copy Action 13
    [Begin Action 14]
    91,0,0,0,2
    [Begin Action 20]
    Copy Action 21
    [Begin Action 21]
    Copy Action 20
    [Begin Action 22]
    Copy Action 22
    [Begin Action 23]
    Copy Action 99
    [Begin Action 24]
    Copy Action bogus
    91,0,0,0,2
    [Begin Action 25]
    82,0,0,0,2
    [Begin Action 26]
    """;
var copyTable = AirActionTable.Read("copies.air", System.Text.Encoding.ASCII.GetBytes(copies));
foreach (int id in new[] { 10, 11, 12, 14 })
{
    var action = copyTable[id];
    if (action.LoopStart != 1 || action.Elements.Count != 2 ||
        action.Elements[0].AttackBoxes.Single() != new AirBox(-3, -5, 6, 4) ||
        action.Elements[1].Display.DestinationAlpha != 35)
        throw new Exception($"Copied or empty action {id} must keep its target's loop, frames, boxes and alpha.");
}
var aliasCursor = copyTable[10].CreateCursor();
var originalCursor = copyTable[13].CreateCursor();
aliasCursor.Advance();
aliasCursor.Advance();
if (aliasCursor.Presented.GetVisualPose().Offset.X != 5 || originalCursor.State.Time != 0)
    throw new Exception("Copied AIR must preserve interpolation without sharing mutable cursor state.");
foreach (int id in new[] { 20, 21, 22, 23 })
{
    try { _ = copyTable[id]; }
    catch (KeyNotFoundException) { continue; }
    throw new Exception($"Unresolved, cycle or self-alias AIR action {id} must be deleted.");
}
if (copyTable[24].Elements.Single().Group != 82 || copyTable[26].Elements.Count != 0)
    throw new Exception("An invalid copy skips the rest of its block and a terminal empty action stays empty.");
Console.WriteLine("AIR forward aliases, duplicates, empty actions, cycles, interpolation and independent cursors passed.");

var temp = Directory.CreateTempSubdirectory("cross-air-");
try
{
    string dir = temp.FullName;
    File.WriteAllText(Path.Combine(dir, "config.ini"), "[Common]\nAir=common.air\nCmd=\nConst=\nStates=\nFX=\n");
    File.WriteAllText(Path.Combine(dir, "copy.def"), "[Info]\nname=CopyTester\n[Files]\nanim=copy.air\n");
    File.WriteAllText(Path.Combine(dir, "copy.air"),
        "[Begin Action 2]\nCopy Action 20\n[Begin Action 8]\n3,4,5,6,7\n[Begin Action 9]\nCopy Action 90\n");
    File.WriteAllText(Path.Combine(dir, "common.air"),
        "[Begin Action 20]\nCopy Action 8\n[Begin Action 8]\n99,1,2,3,4\n[Begin Action 9]\n77,1,2,3,4\n");
    var pkg = new CharacterPackageImporter(dir, "copy.def", "config.ini").Reload();
    var merged = AirActionTable.Load(dir, pkg);
    if (merged[2].Elements.Single() is not { Group: 3, Source: "copy.air" } ||
        merged[20].Elements.Single().Group != 3 || merged[8].Elements.Single().Group != 3)
        throw new Exception("Character AIR resolves copies after merging common files while retaining character precedence.");
    try
    {
        _ = merged[9];
        throw new Exception("Missing copy target cannot be rescued by a shadowed common action.");
    }
    catch (KeyNotFoundException) { }
    Console.WriteLine("Cross-file AIR aliases and character precedence passed.");
}
finally { temp.Delete(recursive: true); }

const string boxBoundary = """
    [Begin Action 700]
    Clsn2Default: 1
    Clsn2[0] = 9,4,-5,-12
    7,10,0,0,2,,,1,1,0
    Clsn2: 1
    Clsn2[0] = 98,99,91,92
    7,11,8,0,0,,,1,1,10
    LoopStart
    Clsn2: 0
    Interpolate Offset
    7,12,16,0,2,,,1,1,20
    Interpolate Angle
    7,13,24,0,3,,,1,1,50
    LoopStart

    [Begin Action 701]
    Clsn1Default: 1
    Clsn1[0] = 6,7,-2,-3
    7,20,0,0,2
    Clsn1: 2
    Clsn1[0] = 9,5,1,3
    7,21,0,0,-1
    """;
var boxTable = AirActionTable.Read("box-boundary.air", System.Text.Encoding.ASCII.GetBytes(boxBoundary));
var author = boxTable[700];
var fallbackBox = new AirBox(-5, -12, 9, 4);
if (author.LoopStart != 2 || author.Elements[1].HurtBoxes.Single() != new AirBox(91, 92, 98, 99)
    || author.Elements[2].HurtBoxes.Count != 0 || author.Elements[3].HurtBoxes.Single() != fallbackBox)
    throw new Exception("Zero-duration AIR elements consume their own boxes, and explicit zero clears just one element.");
var loopCursor = author.CreateCursor();
(int Display, int Logic, int DisplayTime, int Clock)[] phases =
    [(0,0,0,1),(0,2,1,2),(2,2,0,3),(2,3,1,4),(3,3,0,5),(3,3,1,6),(3,2,2,7),(2,2,0,3)];
for (int i = 0; i < phases.Length; i++)
{
    loopCursor.Advance();
    if ((loopCursor.Presented.ElementIndex, loopCursor.State.ElementIndex, loopCursor.Presented.ElementTime,
        loopCursor.State.Time) != phases[i])
        throw new Exception($"AIR frame phases disagree at frame {i + 1}: display vs logic vs loop.");
}
if (loopCursor.Presented.Element!.HurtBoxes.Count != 0)
    throw new Exception("Loop restart must show the explicit clear, not the previous element's inherited boxes.");
var holdCursor = boxTable[701].CreateCursor();
for (int i = 0; i < 13; i++) holdCursor.Advance();
if (holdCursor.Presented.Element is not { Number: 21 } hold || holdCursor.State.ElementTime != 11 ||
    !hold.AttackBoxes.SequenceEqual(new[] { new AirBox(1, 3, 9, 5), new AirBox() }))
    throw new Exception("Terminal minus-one stays visible and preserves the malformed box-list padding rule.");
Console.WriteLine("AIR authored boxes, explicit clear, zero-duration skip, loop phase and terminal hold passed.");
