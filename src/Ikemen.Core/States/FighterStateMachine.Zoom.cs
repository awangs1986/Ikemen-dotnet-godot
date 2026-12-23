// Ikemen GO v1.0.0 compiler_functions.go CharCompiler.zoom and bytecode.go zoom.Run.
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal CameraZoomEffect? Zoom { get; set; }

    private void StartCameraZoom(CnsExpression[] position, Dictionary<string, CnsExpression> parameters)
    {
        float x = position.Length > 0 ? position[0](this).Single * LocalScale : 0;
        float y = position.Length > 1 ? position[1](this).Single * LocalScale : 0;
        float scale = parameters.TryGetValue("scale", out var scaleExpression) ? scaleExpression(this).Single : 1;
        if (scale <= 0)
        {
            Warn($"invalid Zoom scale value: {scale}");
            scale = 1;
        }
        float lag = ReadLag("lag");
        float endLag = ReadLag("endlag");
        if (parameters.TryGetValue("camerabound", out var cameraBound))
            Zoom?.SetCameraBound(cameraBound(this).Boolean);
        int time = parameters.TryGetValue("time", out var timeExpression) ? timeExpression(this).Integer : 1;
        if (parameters.TryGetValue("stagebound", out var stageBound))
            Zoom?.SetStageBound(stageBound(this).Boolean);
        Zoom?.Start(new(x, y, 0), scale, lag, endLag, time);

        float ReadLag(string name)
        {
            float value = parameters.TryGetValue(name, out var expression) ? expression(this).Single : 0;
            if (value < 0 || value > 1)
            {
                Warn($"invalid Zoom {name} value: {value}");
                return 0;
            }
            return value;
        }
    }
}
