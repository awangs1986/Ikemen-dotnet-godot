// The stock GLSL pairs and GL_RGBA8_SNORM pipeline are from Ikemen GO v1.0.0.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Godot;

namespace Ikemen.Godot;

/// <summary>Adapts the installed stock post-processing shaders to Godot's logical frame.</summary>
internal static class GodotDesktopFilters
{
    private const string Header = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        """;

    // The original ping-pong targets are signed normalized 8-bit colors. Encode
    // the signed sample lattice in an 8-bit Godot target before the next pass.
    private const string SignedColor = """
        vec3 decode_signed_color(vec3 value) {
            return (value * 255.0 - 128.0) / 127.0;
        }
        """;

    public static IReadOnlyList<string> Read(string contentRoot, IEnumerable<string> references)
    {
        var shaders = new List<string>();
        foreach (string reference in references)
        {
            try
            {
                string path = Path.GetFullPath(reference.Replace('\\', '/'), contentRoot);
                string vertex = ReadSource(path + ".vert");
                string fragment = ReadSource(path + ".frag");
                string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(vertex + "\0" + fragment)));
                string? varying = digest switch
                {
                    // HQ2x and HQ4x carry a stencil of texture samples in the vertex outputs.
                    "91C55A06978149B53CA3545A4AC182D4C54AB1A50BAA28ECB01D7C3D0FC07AFE" or
                    "7D33911A0AA3378C22F7EB449CA7B85D3E9D7EFF4AF48ED27BC0C94ACFF6A8F1" => "vec4 TexCoord[7]",
                    "1EA2EF925DF6FC3CA67E76479AADA40F6FC7177A1A9E4FD685F14D3832BBA083" => "vec3 vTexCoord",
                    _ => null,
                };
                if (varying is null)
                {
                    GD.PushWarning($"Video.ExternalShaders: '{reference}' does not match a supported Ikemen GO v1.0.0 shader pair.");
                    continue;
                }

                shaders.Add(Adapt(vertex, fragment, varying));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                GD.PushWarning($"Video.ExternalShaders: unable to load '{reference}': {error.Message}");
            }
        }
        return shaders;
    }

    public static ShaderMaterial Material(string code)
    {
        using var shader = new Shader { Code = code };
        return new ShaderMaterial { Shader = shader };
    }

    public static ShaderMaterial DisplayMaterial() => Material($$"""
        {{Header}}
        {{SignedColor}}
        void fragment() {
            COLOR = vec4(decode_signed_color(texture(TEXTURE, UV).rgb), 1.0);
        }
        """);

    private static string ReadSource(string path) => File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string MainBody(string source)
    {
        int start = source.IndexOf('{', source.IndexOf("void main", StringComparison.Ordinal));
        return source[(start + 1)..source.LastIndexOf('}')];
    }

    // This adapter is only used after matching the original vertex and fragment
    // pair. Coordinate/sampler/output substitutions retain the authored stencils
    // and arithmetic. The viewport UV has its vertical origin at the top.
    private static string Adapt(string vertex, string fragment, string varying)
    {
        var vertexBody = MainBody(vertex)
            .Replace("gl_Position = vec4(VertCoord, 0.0, 1.0);", "", StringComparison.Ordinal)
            .Replace("(VertCoord + 1.0) / 2.0", "vec2(UV.x, 1.0 - UV.y)", StringComparison.Ordinal);
        int declarations = fragment.IndexOf("const float", StringComparison.Ordinal);
        string constants = declarations >= 0 ? fragment[declarations..fragment.IndexOf("void main", declarations, StringComparison.Ordinal)] : "";
        var fragmentBody = MainBody(fragment)
            .Replace("COMPAT_TEXTURE(Texture,", "SAMPLE_INPUT(", StringComparison.Ordinal)
            .Replace("gl_FragCoord.y", "(floor((1.0 - UV.y) / TEXTURE_PIXEL_SIZE.y) + 0.5)", StringComparison.Ordinal)
            .Replace("FragColor", "COLOR", StringComparison.Ordinal);

        return $$"""
            {{Header}}
            varying {{varying}};
            uniform bool input_is_signed = false;
            {{SignedColor}}

            vec2 canvas_uv(vec2 gl_uv) {
                return vec2(gl_uv.x, 1.0 - gl_uv.y);
            }

            vec4 decode_input(vec4 sample) {
                if (input_is_signed) sample.rgb = decode_signed_color(sample.rgb);
                return sample;
            }

            // Keep TEXTURE directly in the fragment expression. Godot's headless
            // shader compiler cannot forward the built-in sampler as an argument.
            #define SAMPLE_INPUT(gl_uv) decode_input(texture(TEXTURE, canvas_uv(gl_uv)))

            {{constants}}
            void vertex() {
                vec2 TextureSize = 1.0 / TEXTURE_PIXEL_SIZE;
                {{vertexBody}}
            }

            void fragment() {
                {{fragmentBody}}
                vec3 code = roundEven(clamp(COLOR.rgb, vec3(-1.0), vec3(1.0)) * 127.0) + 128.0;
                COLOR = vec4(code / 255.0, 1.0);
            }
            """;
    }
}
