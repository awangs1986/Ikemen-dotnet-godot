using System;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal sealed record ForceFeedbackDefinition(CnsExpression[] Frequency, CnsExpression[] Amplitude);

public sealed partial class FighterStateProgram
{
    private ForceFeedbackDefinition CompileForceFeedback(Section section, int number)
    {
        UsesForceFeedback = true;
        if (section.Get("waveform") is { } waveform && CharacterIni.Unquote(waveform.Text, files: false).ToLowerInvariant() is not
            ("off" or "sine" or "square" or "sinesquare"))
            throw new StateCompileException(new(waveform.Source, waveform.Line, number, "forcefeedback", waveform.Key,
                waveform.Text, "Invalid ForceFeedback waveform."));
        return new(Arguments("freq"), Arguments("ampl"));

        CnsExpression[] Arguments(string key)
        {
            if (section.Get(key) is not { } field) return [];
            try
            {
                var values = NewExpressionCompiler(field.Text, section.Locals).CompileArguments();
                if (values.Length is < 1 or > 4) throw new FormatException("Expected one to four ForceFeedback coefficients.");
                return values;
            }
            catch (FormatException error)
            {
                throw new StateCompileException(new(field.Source, field.Line, number, "forcefeedback", field.Key,
                    field.Text, error.Message));
            }
        }
    }
}
