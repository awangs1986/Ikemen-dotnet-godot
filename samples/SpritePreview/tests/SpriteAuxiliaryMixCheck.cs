using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class SpriteAuxiliaryMixCheck : Node
{
    private const string Fragment = """
        /* Constrained original GL33 sprite fragment */
        in vec2 texcoord;
        out vec4 FragColor;
        uniform float p15;
        uniform sampler2D tex1;
        void main() {
            vec3 auxiliary = texture(tex1, texcoord).rgb;
            FragColor = vec4(mix(vec3(-0.25, .5, 7.5e-1), auxiliary, clamp(p15, 0.0, 1.0)), 1.0);
        }
        """;

    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length != 1) throw new ArgumentException("Pass the path to SpriteDuel/content/duel.zip.");
            Check(args[0]);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void Require(bool valid, string failure)
    {
        if (!valid) throw new InvalidOperationException(failure);
    }

    private void Check(string archive)
    {
        string game = Directory.CreateTempSubdirectory("sprite-aux-mix-").FullName;
        try
        {
            ZipFile.ExtractToDirectory(archive, game);
            string actor = Path.Combine(game, "chars/hit-confirm");
            string valid = Fragment.Replace("p15", "p3")
                .Replace("    vec3 auxiliary = texture(tex1, texcoord).rgb;\n", "")
                .Replace(", auxiliary, clamp", ", texture(tex1, texcoord).rgb, clamp");
            File.WriteAllText(Path.Combine(actor, "aux15.frag"), Fragment);
            File.WriteAllText(Path.Combine(actor, "aux3.frag"), valid);
            var rejects = new[]
            {
                Fragment.Replace("clamp(p15", "clamp(p14"),
                Fragment.Replace("p15", "p16"),
                Fragment.Replace("texture(tex1", "texture(tex2"),
                Fragment.Replace("7.5e-1", "1e99"),
                Fragment.Replace("1.0);", "1.0); FragColor.r = 0.0;"),
            };
            string p1 = File.ReadAllText(Path.Combine(actor, "robot.def")).Replace("st4 = round.cns", "st4 = round.cns\nst5 = aux.zss");
            string p2 = File.ReadAllText(Path.Combine(actor, "robot.def")).Replace("sprite = robot.sff", "sprite = aux-receiver.sff");
            File.WriteAllBytes(Path.Combine(actor, "aux-receiver.sff"),
                WithTrueColorMarker(File.ReadAllBytes(Path.Combine(actor, "robot.sff"))));
            File.WriteAllText(Path.Combine(actor, "aux-p2.def"), p2);
            int i = 0;
            string definitions = "[Shaders]\naux15 = aux15.frag\naux3 = aux3.frag\noutside = outside.frag\n";
            // Original-valid GLSL, but a translucent output is outside this import lane.
            File.WriteAllText(Path.Combine(actor, "outside.frag"), Fragment.Replace(")), 1.0);", ")), 0.75);"));
            foreach (string rejection in rejects)
            {
                File.WriteAllText(Path.Combine(actor, $"reject{i}.frag"), rejection);
                definitions += $"reject{i} = reject{i}.frag\n";
                i++;
            }
            File.WriteAllText(Path.Combine(actor, "aux-p1.def"), p1 + "\n" + definitions);
            var steps = new[]
            {
                """ShaderSet { redirectid: (P2, ID); shader: "aux15"; time: -1; shaderparam.p15: 0.25; shadertex1.spr: 0,1; }""",
                """ShaderSet { redirectid: (P2, ID); time: -1; shaderparam.p15: 0.75; }""",
                """ShaderSet { redirectid: (P2, ID); shader: "aux3"; time: -1; shaderparam.p3: -0.25; shadertex1.spr: 0,0; }""",
                """ShaderSet { redirectid: (P2, ID); time: -1; shadertex1.spr: 65535,0; }""",
                """ShaderSet { redirectid: (P2, ID); time: 1; shadertex1.spr: 0,1; }""",
                "", // The previously active timer expires here.
                """ShaderSet { redirectid: (P2, ID); shader: "aux15"; time: -1; shaderparam.p15: 0.375; shadertex1.spr: 0,1; }""",
                """ShaderSet { redirectid: (P2, ID); shader: "not_registered"; time: -1; }""",
                """ShaderSet { redirectid: (P2, ID); shader: "outside"; time: -1; }""",
                """ShaderSet { redirectid: (P2, ID); shader: "aux15"; time: -1; }""",
                """ShaderSet { redirectid: (P2, ID); time: -1; shadertex1.spr: 42,7; }""",
            };
            // Clear between rejected sources: an invalid name must neither attach a
            // material nor silently select the previously working fragment.
            string script = "[Statedef -3]\n";
            for (i = 0; i < rejects.Length; i++)
                script += $$"""
                    if GameTime = {{5 + i}} {
                        ShaderSet { redirectid: (P2, ID); time: 0; }
                        ShaderSet { redirectid: (P2, ID); shader: "reject{{i}}"; time: -1; shadertex1.spr: 0,1; }
                    }
                    """ + "\n";
            for (i = 0; i < steps.Length; i++)
                if (steps[i].Length > 0) script += $"if GameTime = {10 + i} {{ {steps[i]} }}\n";
            File.WriteAllText(Path.Combine(actor, "aux.zss"), script);
            var definition = MatchDefinition.Load(game, "chars/hit-confirm/aux-p1.def", "chars/hit-confirm/aux-p2.def",
                "stages/robot-duel.def", "reference/fight.def", "reference/config.ini", matchWins: 1);
            var match = definition.Start(783);
            var receiverArchive = definition.GetFighterArt(2).Sprites!;
            Require(receiverArchive.Find(42, 7) is { IsTrueColor: true, Width: 1, Height: 1 },
                "Negative fixture must contain a real truecolor SFF sprite.");
            var import = new SpriteActionImporter();
            using var body = new Sprite2D();
            using var blend = new GodotFighterSpriteBlend(body);
            var warnings = new GodotFightSpriteWarnings();
            FighterFrame Step(FightingMatch instance) => instance.Step(new(instance.NextFrame, default, default)).Player2;
            void Present(FighterFrame fighter)
            {
                import.PresentForFight(body, definition.GetFighterArt(2), fighter, 1, warnings);
                blend.Show(fighter, 1, null);
            }
            for (i = 0; i <= 5; i++)
            {
                var red = Step(match);
                Present(red);
                Require(red.SpriteShader is null, $"Unsupported source attached at frame {i}.");
            }

            var armed = Step(match);
            CheckFrame(armed, .25f, 1);
            var shader = (ShaderMaterial)body.Material;
            var tex = shader.GetShaderParameter("tex1").AsGodotObject() as ImageTexture;
            Require(tex is not null, "An actual Texture must bind to tex1.");
            ulong firstTextureId = tex!.GetInstanceId();
            var captured = match.CaptureSnapshot();
            var sameSprite = Step(match);
            CheckFrame(sameSprite, .75f, 1);
            Require(((ShaderMaterial)body.Material).GetShaderParameter("tex1").AsGodotObject()!.GetInstanceId() ==
                firstTextureId, "Uniform-only updates must preserve the bound texture.");
            CheckFrame(Step(match), -.25f, 0);
            Require(((ShaderMaterial)body.Material).GetShaderParameter("tex1").AsGodotObject()!.GetInstanceId() !=
                firstTextureId, "A different SFF sprite must rebind tex1.");
            var missing = Step(match);
            Present(missing);
            Require(missing.SpriteShader is null && body.Material != shader, "Missing sprite left a stale material.");
            CheckFrame(Step(match), -.25f, 1);
            Require(Step(match).SpriteShader is null, "Shader lifetime did not expire.");
            CheckFrame(Step(captured.Restore()), .75f, 1);
            CheckFrame(Step(match), .375f, 1);
            CheckFrame(Step(match), .375f, 1); // Unregistered alias retains the working mix.
            var unsupported = Step(match);
            Present(unsupported);
            Require(unsupported.SpriteShader is null && body.Material != shader,
                "Declared but unsupported replacement left previous mix visible.");
            CheckFrame(Step(match), .375f, 1); // Shader inputs survived the unsupported replacement.
            var trueColor = Step(match);
            Present(trueColor);
            Require(trueColor.SpriteShader is null && body.Material != shader,
                "Truecolor auxiliary sprite triggered unsupported sampling.");
            GD.Print("PASS restricted original sprite fragment rejects unsupported syntax and binds actor material, pN, and receiver raw SFF texture");

            void CheckFrame(FighterFrame frame, float weight, int number)
            {
                Require(frame.SpriteShader?.AuxiliaryMix is { } sample && sample.Weight == weight &&
                    ReferenceEquals(sample.StaticTexture, receiverArchive.Find(0, number)),
                    $"Frame lost receiver's raw SFF or authored parameter for {weight} / 0,{number}.");
                Present(frame);
                var material = body.Material as ShaderMaterial ?? throw new InvalidOperationException("Expected actual ShaderMaterial.");
                Require(material.GetShaderParameter("mix_weight").AsSingle() == weight &&
                    material.GetShaderParameter("constant_rgb").AsVector3().IsEqualApprox(new(-.25f, .5f, .75f)) &&
                    material.GetShaderParameter("tex1").AsGodotObject() is ImageTexture,
                    "Material did not receive evaluated GLSL operands.");
            }
        }
        finally { Directory.Delete(game, recursive: true); }
    }
    // Relocate the stock SFFv2 sprite directory and add one actual RGBA texel,
    // leaving the stock indexed entries/palette and their data offsets untouched.
    private static byte[] WithTrueColorMarker(byte[] stock)
    {
        int table = BinaryPrimitives.ReadInt32LittleEndian(stock.AsSpan(36));
        int count = BinaryPrimitives.ReadInt32LittleEndian(stock.AsSpan(40));
        int local = BinaryPrimitives.ReadInt32LittleEndian(stock.AsSpan(52));
        const int entrySize = 28;
        int added = stock.Length + count * entrySize;
        int pixels = added + entrySize;
        var result = new byte[pixels + 4];
        stock.CopyTo(result, 0);
        stock.AsSpan(table, count * entrySize).CopyTo(result.AsSpan(stock.Length));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(36), stock.Length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(40), count + 1);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(56), result.Length - local);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(added), 42);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(added + 2), 7);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(added + 4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(added + 6), 1);
        result[added + 15] = 32;
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(added + 16), pixels - local);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(added + 20), 4);
        result[pixels] = 255;
        result[pixels + 3] = 255;
        return result;
    }
}
