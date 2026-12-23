// Ikemen GO v1.0.0 compiler_functions.go targetBind parameters.
using System;
using System.Collections.Generic;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

public sealed partial class FighterStateProgram
{
    private CnsExpression[] CompilePosition(IniValue field, int state, string controller, IReadOnlyDictionary<string, int>? locals,
        int maxComponents = 3)
    {
        try
        {
            var values = NewExpressionCompiler(field.Text, locals).CompileArguments();
            if (values.Length < 1 || values.Length > maxComponents)
                throw new FormatException(maxComponents switch
                {
                    2 => "Specify one or two coordinates.",
                    3 => "Specify one to three coordinates.",
                    _ => "Specify one to four rectangle coordinates.",
                });
            return values;
        }
        catch (FormatException error)
        {
            throw new StateCompileException(new(field.Source, field.Line, state, controller, field.Key, field.Text, error.Message));
        }
    }
}
