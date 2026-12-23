// Ikemen GO v1.0.0 bytecode.go BgPalFX and system.go palfxvar / palfxvar2.
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal StagePalette? BackgroundPalette { get; set; }

    private void ApplyBackgroundPalette(StateController controller)
    {
        int id = controller.Parameters.TryGetValue("id", out var filter) ? filter(this).Integer : -1;
        int index = controller.Parameters.TryGetValue("index", out var order) ? order(this).Integer : -1;
        var definition = controller.DefinePaletteEffect!(this, null);
        BackgroundPalette?.Apply(id, index, definition);
    }

    internal CnsValue ReadPaletteVariable(string key, bool background, bool all)
    {
        var effect = all ? BackgroundPalette?.All : background ? BackgroundPalette?.Global : paletteEffect.Presented;
        // Char.palfxvar checks the last refresh's enable flag, not the newly
        // written duration. The last visible sample can have zero ticks left.
        int time = all ? BackgroundPalette?.AllTime ?? 0 : background ? BackgroundPalette?.GlobalTime ?? 0 :
            effect.HasValue ? paletteEffect.Remaining : 0;
        return key switch
        {
            "time" => new(time),
            "add.r" => new(effect?.Add.Red ?? 0),
            "add.g" => new(effect?.Add.Green ?? 0),
            "add.b" => new(effect?.Add.Blue ?? 0),
            "mul.r" => new(effect?.Multiply.Red ?? 256),
            "mul.g" => new(effect?.Multiply.Green ?? 256),
            "mul.b" => new(effect?.Multiply.Blue ?? 256),
            "color" => CnsValue.Float((effect?.Color ?? 1) * 256),
            "hue" => CnsValue.Float((effect?.Hue ?? 0) * 256),
            "invertall" => new(effect?.Invert == true ? 1 : 0),
            "invertblend" => new(effect?.InvertBlend ?? 0),
            _ => default
        };
    }
}
