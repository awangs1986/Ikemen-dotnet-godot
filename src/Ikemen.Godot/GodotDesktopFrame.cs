using System.Collections.Generic;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Composites the fixed-resolution game frame before scaling it to the client area.</summary>
public sealed class GodotDesktopFrame
{
    public SubViewportContainer Output { get; } = new() { Stretch = true };
    public SubViewport GameViewport { get; } = new() { RenderTargetUpdateMode = SubViewport.UpdateMode.Always };

    private readonly List<SubViewportContainer> shaderPasses = new();

    internal const string OpaqueOutput = "ikemen_opaque_output";

    public GodotDesktopFrame(bool bilinear) : this(bilinear, eightBitBlending: false) { }

    public GodotDesktopFrame(bool bilinear, bool eightBitBlending) : this(bilinear, eightBitBlending, []) { }

    public GodotDesktopFrame(DesktopStartupPlan startup, IEnumerable<string> shaders)
        : this(startup.Video.LinearWindowScale, true, GodotDesktopFilters.Read(startup.ContentRoot, shaders))
    {
        GodotDesktopBootstrap.SetMsaa(GameViewport, startup.Video.Msaa);
    }

    private GodotDesktopFrame(bool bilinear, bool eightBitBlending, IReadOnlyList<string> shaders)
    {
        bool opaqueOutput = eightBitBlending && RenderingServer.GetCurrentRenderingMethod() == "gl_compatibility";
        if (opaqueOutput)
        {
            // Compatibility uses an 8-bit color target for transparent viewports. The desktop client is opaque.
            GameViewport.TransparentBg = true;
            GameViewport.SetMeta(OpaqueOutput, true);
            // A transparent target clears to zero, so draw the opaque viewport's usual clear color underneath.
            var clearLayer = new CanvasLayer { Layer = -1 };
            var clearColor = RenderingServer.GetDefaultClearColor();
            clearColor.A = 1;
            var clear = new ColorRect { Color = clearColor, MouseFilter = Control.MouseFilterEnum.Ignore };
            GameViewport.AddChild(clearLayer);
            clearLayer.AddChild(clear);
            clear.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            if (shaders.Count == 0)
                Output.Material = GodotDesktopFilters.Material(
                    "shader_type canvas_item; render_mode unshaded; void fragment() { COLOR.a = 1.0; }");
        }
        // The root window maps the game-sized logical rect to the current client area.
        // The container also forwards input in those same logical coordinates.
        Output.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        SubViewportContainer input = Output;
        if (shaders.Count > 0)
        {
            // Nest the passes so Godot renders a dependency before its consumer
            // and forwards logical input through the same viewport containers.
            Output.Material = GodotDesktopFilters.DisplayMaterial();
            for (int i = shaders.Count - 1; i >= 0; i--)
            {
                var target = new SubViewport
                {
                    Disable3D = true, TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
                };
                input.AddChild(target);
                var material = GodotDesktopFilters.Material(shaders[i]);
                material.SetShaderParameter("input_is_signed", i > 0);
                input = new SubViewportContainer { Stretch = true, Material = material };
                target.AddChild(input);
                input.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                shaderPasses.Add(input);
            }
        }
        input.AddChild(GameViewport);
        SetFilter(bilinear);
    }

    public void SetFilter(bool bilinear)
    {
        var filter = bilinear ? CanvasItem.TextureFilterEnum.Linear : CanvasItem.TextureFilterEnum.Nearest;
        Output.TextureFilter = filter;
        foreach (var pass in shaderPasses) pass.TextureFilter = filter;
    }
}
