// Ikemen GO v1.0.0 compiler.go stateCompileZSS, stateBlock, subBlock and letAssign.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

internal sealed record StateBranch(CnsExpression? Test, List<StateStatement> WhenTrue,
    List<StateStatement> WhenFalse, int Persistent, bool IgnoreHitPause) : StateStatement
{
    internal StateForLoop? ForLoop { get; init; }
    internal CnsExpression? WhileCondition { get; init; }
    internal bool CanEnterHitPause { get; } = IgnoreHitPause || WhenTrue.Exists(RunsInHitPause) || WhenFalse.Exists(RunsInHitPause);

    internal static bool RunsInHitPause(StateStatement statement) =>
        statement is StateBranch { CanEnterHitPause: true } or StateController { RunDuringHitPause: true };
}

internal sealed record StateForLoop(int? ControlSlot, CnsExpression Start, CnsExpression End, CnsExpression Step);
internal sealed record StateLoopControl(bool Break) : StateStatement;

internal sealed record StateLocalAssignment(int Slot, CnsExpression Value) : StateStatement;
internal sealed record StateExpressionStatement(CnsExpression Value) : StateStatement;

internal sealed record StateFunctionCall(string Name, CnsExpression[] Arguments, int[] Returns) : StateStatement;

internal sealed record StateFunction(int LocalCount, int ArgumentCount, int ReturnCount, List<StateStatement> Body);

public sealed partial class FighterStateProgram
{
    // Upstream stores StateDef +1 among the special states, separate from the regular state 1.
    internal const int PostStateNumber = -10;
    internal readonly Dictionary<string, StateFunction> Functions = new(StringComparer.Ordinal);

    private sealed class ZssCompiler(FighterStateProgram program, string path, byte[] bytes)
    {
        private readonly string text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        private readonly HashSet<int> defined = new();
        private readonly HashSet<string> definedFunctions = new(StringComparer.Ordinal);
        private int index;
        private int line = 1;
        private int? stateNumber;
        private Dictionary<string, int> locals = null!;
        private int localCount;

        internal void Compile()
        {
            SkipTrivia();
            while (!AtEnd)
            {
                int headerLine = line;
                stateNumber = null;
                Expect('[');
                string header = ReadName();
                if (header == "function")
                {
                    ReadFunction(headerLine);
                    SkipTrivia();
                    continue;
                }
                if (header != "statedef")
                    throw Invalid(headerLine, "section", header, "Expected a StateDef or Function section.");

                string numberText = ReadValue(";]");
                int number = program.ReadStateNumber(path, headerLine, numberText);
                stateNumber = number;
                if (!defined.Add(number))
                    throw Invalid(headerLine, "number", numberText, "Duplicate ZSS StateDef in this file.");

                // The first positive definition wins. Later definitions must still compile.
                // ZSS always appends shared negative blocks with a fresh local name scope.
                if (!program.States.TryGetValue(number, out var state))
                    program.States.Add(number, state = new());
                else if (number >= 0)
                    state = new();
                locals = new(StringComparer.Ordinal);
                localCount = state.LocalCount;
                var section = new Section(header, headerLine);
                if (Take(';')) ReadFields(section, ']', requireTrailingSeparator: true);
                Expect(']');
                RequireLineEnd();
                program.CompileDefinition(path, number, section, state);
                ReadBody(state.Statements, depth: 0);
                state.LocalCount = localCount;
            }
        }

        private void ReadFunction(int headerLine)
        {
            string name = ReadLocalName(headerLine);
            if (!definedFunctions.Add(name))
                throw Invalid(headerLine, "function", name, "Duplicate ZSS function in this file.");
            Expect('(');
            var arguments = ReadNames(')', headerLine, allowEmpty: true);
            var returns = ReadNames(']', headerLine, allowEmpty: true);
            RequireLineEnd();

            locals = new(StringComparer.Ordinal);
            localCount = 0;
            foreach (string argument in arguments)
                locals[argument] = AllocateLocal(headerLine, argument);
            foreach (string result in returns)
            {
                if (result == "_" || locals.ContainsKey(result))
                    throw Invalid(headerLine, "function", result, "Invalid or duplicate ZSS return name.");
                locals.Add(result, AllocateLocal(headerLine, result));
            }
            var body = new List<StateStatement>();
            try { ReadBody(body, depth: 0); }
            catch (StateCompileException error) when (error.Diagnostic.State is not null)
            {
                throw new StateCompileException(error.Diagnostic with { State = null });
            }
            // Calls bind after loading; the first function provided by the character or its shared files wins.
            program.Functions.TryAdd(name, new(localCount, arguments.Count, returns.Count, body));
        }

        private void ReadBody(List<StateStatement> statements, int depth, bool inLoop = false, bool switchCase = false)
        {
            while (true)
            {
                SkipTrivia();
                if (switchCase && (Current == '}' || IsNameAtCursor("case") || IsNameAtCursor("default"))) return;
                if (depth == 0 && (AtEnd || Current == '[')) return;
                if (depth != 0 && Take('}')) return;
                int statementLine = line;
                string name = ReadName();
                switch (name)
                {
                    case "if" or "persistent" or "ignorehitpause" or "for" or "while" or "switch":
                        statements.Add(ReadBlock(name, depth, statementLine, atRoot: depth == 0, inLoop));
                        break;
                    case "map" or "var" or "fvar" or "sysvar" or "sysfvar":
                        string value = name + ReadValue(";");
                        var expression = program.CompileValue(new(name, value, path, statementLine), stateNumber,
                            name, locals: locals);
                        Expect(';');
                        statements.Add(new StateExpressionStatement(expression));
                        break;
                    case "let":
                        ReadLocal(statements, statementLine);
                        break;
                    case "call":
                        statements.Add(ReadCall(statementLine, []));
                        break;
                    case "break" or "continue":
                        if (!inLoop) throw Invalid(statementLine, "statement", name, "Expected an enclosing ZSS loop.");
                        Expect(';');
                        statements.Add(new StateLoopControl(name == "break"));
                        break;
                    default:
                        var section = new Section(name, statementLine) { Locals = locals };
                        section.Fields.Add(new("type", name, path, statementLine));
                        Expect('{');
                        ReadFields(section, '}');
                        section.ZssControllerEndLine = line;
                        Expect('}');
                        var controller = program.CompileController(path, stateNumber ?? 0, section, implicitTrigger: true);
                        if (controller.Kind != "null") statements.Add(controller);
                        break;
                }
                if (depth == 0) RequireLineEnd();
            }
        }

        private int ReadPersistence(int statementLine)
        {
            if (stateNumber is null)
                throw Invalid(statementLine, "persistent", "", "Persistent cannot be used in a function.");
            if (stateNumber < 0)
                throw Invalid(statementLine, "persistent", "", "Persistent cannot be used in a negative state.");
            Expect('(');
            string argument = ReadValue(")");
            if (argument.StartsWith('+') ||
                !int.TryParse(argument, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int persistent))
                throw Invalid(statementLine, "persistent", argument, "Expected a 32-bit integer in persistent.");
            Expect(')');
            return persistent <= 0 ? int.MaxValue : persistent;
        }

        private StateBranch ReadBlock(string token, int depth, int statementLine, bool atRoot, bool inLoop)
        {
            if (depth >= 256)
                throw Invalid(statementLine, "if", "", "ZSS conditional nesting exceeds 256 blocks.");
            int? interval = null;
            bool ignoreHitPause = false;
            while (token is "persistent" or "ignorehitpause")
            {
                if (token == "persistent" && interval is null) interval = ReadPersistence(line);
                else if (token == "ignorehitpause" && !ignoreHitPause) ignoreHitPause = true;
                else throw Invalid(line, token, token, "Duplicate ZSS block modifier.");
                SkipTrivia();
                token = Current == '{' ? "" : ReadName();
            }

            CnsExpression? test = null;
            StateForLoop? loop = null;
            bool conditional = token == "if";
            if (conditional || token == "while")
            {
                int conditionLine = line;
                string condition = ReadValue("{");
                test = program.CompileValue(new(token, condition, path, conditionLine), stateNumber, token, locals: locals);
            }
            else if (token == "for") loop = ReadForLoop();
            else if (token == "switch")
                return new(null, ReadSwitch(depth, inLoop, statementLine), [], interval ?? 1, ignoreHitPause);
            else if (token.Length != 0)
                throw Invalid(line, "block", token, "Expected 'if', 'for', 'while', 'switch' or a block after the ZSS modifier.");

            Expect('{');
            var whenTrue = new List<StateStatement>();
            ReadBody(whenTrue, depth + 1, inLoop || loop is not null || token == "while");
            if (!conditional) return new(null, whenTrue, [], interval ?? 1, ignoreHitPause) { ForLoop = loop, WhileCondition = test };

            var whenFalse = new List<StateStatement>();
            // Native subBlock can read an else on the next non-comment line.
            // If it is not an else, leave the root statement's line boundary intact.
            int endOfTrueBlock = index;
            int endOfTrueLine = line;
            SkipTrivia();
            if (TakeName("else"))
            {
                SkipTrivia();
                string next = Current == '{' ? "" : ReadName();
                whenFalse.Add(ReadBlock(next, depth + 1, line, atRoot, inLoop));
            }
            else if (atRoot)
            {
                index = endOfTrueBlock;
                line = endOfTrueLine;
            }
            return new(test, whenTrue, whenFalse, interval ?? 1, ignoreHitPause);
        }

        private List<StateStatement> ReadSwitch(int depth, bool inLoop, int statementLine)
        {
            string selector = ReadValue("{");
            Expect('{');
            var cases = new List<(CnsExpression Test, List<StateStatement> Body)>();
            List<StateStatement>? fallback = null;
            while (!Take('}'))
            {
                int labelLine = line;
                if (TakeName("default"))
                {
                    if (fallback is not null) throw Invalid(labelLine, "switch", "default", "Duplicate ZSS default case.");
                    Expect(':');
                    fallback = new();
                    ReadBody(fallback, depth + 1, inLoop, switchCase: true);
                    continue;
                }
                if (!TakeName("case")) throw Invalid(labelLine, "switch", "", "Expected a ZSS case or default.");
                var comparisons = new List<string>();
                do { comparisons.Add(selector + " = " + ReadValue(";:")); }
                while (Take(';'));
                Expect(':');
                // Upstream expands case lists to short-circuit comparisons, re-evaluating the selector for each comparison.
                string condition = string.Join(" || ", comparisons);
                var test = program.CompileValue(new("case", condition, path, labelLine), stateNumber, "switch", locals: locals);
                var body = new List<StateStatement>();
                ReadBody(body, depth + 1, inLoop, switchCase: true);
                cases.Add((test, body));
            }
            if (cases.Count == 0 && fallback is null)
                throw Invalid(statementLine, "switch", selector, "Expected a ZSS case or default.");

            var alternatives = fallback ?? [];
            for (int i = cases.Count - 1; i >= 0; i--)
                alternatives = [new StateBranch(cases[i].Test, cases[i].Body, alternatives, 1, false)];
            return alternatives;
        }

        private StateForLoop ReadForLoop()
        {
            SkipTrivia();
            int? slot = null;
            CnsExpression? initializer = null;
            if (char.IsAsciiLetter(Current) || Current == '_')
            {
                int nameLine = line;
                var names = ReadNames('=', nameLine, allowEmpty: false);
                foreach (string name in names)
                {
                    if (!locals.ContainsKey(name))
                        locals.Add(name, AllocateLocal(nameLine, name));
                }
                slot = locals[names[0]];
                if (names.Count > 1)
                {
                    // Native compiles all the initializers and binds all the names, but
                    // only the first assignment is installed as the loop control.
                    int valueLine = line;
                    string value = ReadValue(";");
                    CnsExpression[] expressions;
                    try
                    {
                        expressions = program.NewExpressionCompiler(value, locals, strictScript: true).CompileArguments();
                    }
                    catch (FormatException error)
                    {
                        throw Invalid(valueLine, "for", value, error.Message);
                    }
                    if (expressions.Length != names.Count)
                        throw Invalid(valueLine, "for", value, "ZSS for initializers must have one expression per name.");
                    initializer = expressions[0];
                }
            }
            var start = initializer ?? ReadExpression("start", ";");
            Expect(';');
            var end = ReadExpression("end", ";{");
            var step = Take(';') ? ReadExpression("step", "{") : _ => new(1);
            return new(slot, start, end, step);

            CnsExpression ReadExpression(string part, string delimiters)
            {
                SkipTrivia();
                int sourceLine = line;
                string expression = ReadValue(delimiters);
                return program.CompileValue(new(part, expression, path, sourceLine), stateNumber, "for", locals: locals);
            }
        }

        private void ReadLocal(List<StateStatement> statements, int statementLine)
        {
            var names = ReadNames('=', statementLine, allowEmpty: false);
            var slots = new int[names.Count];
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                if (!locals.TryGetValue(name, out int slot))
                    locals.Add(name, slot = AllocateLocal(statementLine, name));
                slots[i] = name == "_" ? -1 : slot;
            }
            SkipTrivia();
            if (TakeName("call"))
            {
                statements.Add(ReadCall(statementLine, slots));
                return;
            }
            string value = ReadValue(";");
            var expressions = CompileArguments(statementLine, "let", value);
            if (expressions.Length != slots.Length)
                throw Invalid(statementLine, "let", value, "ZSS local assignments must have one expression per name.");
            Expect(';');
            for (int i = 0; i < slots.Length; i++)
                statements.Add(new StateLocalAssignment(slots[i], expressions[i]));
        }

        private StateFunctionCall ReadCall(int statementLine, int[] returns)
        {
            string name = ReadLocalName(statementLine);
            Expect('(');
            string arguments = ReadValue(";");
            if (!arguments.EndsWith(')'))
                throw Invalid(statementLine, "call", arguments, "Expected ')' before the end of the ZSS call.");
            var compiled = CompileArguments(statementLine, "call", arguments[..^1]);
            Expect(';');
            return new(name, compiled, returns);
        }

        private CnsExpression[] CompileArguments(int statementLine, string role, string value)
        {
            try { return program.NewExpressionCompiler(value, locals).CompileArguments(); }
            catch (FormatException error) { throw Invalid(statementLine, role, value, error.Message); }
        }

        private List<string> ReadNames(char end, int sourceLine, bool allowEmpty)
        {
            var names = new List<string>();
            if (allowEmpty && Take(end)) return names;
            do
            {
                string name = ReadLocalName(sourceLine);
                if (name != "_" && names.Contains(name))
                    throw Invalid(sourceLine, "name", name, "Duplicate ZSS local name.");
                names.Add(name);
            }
            while (Take(','));
            Expect(end);
            return names;
        }

        private string ReadLocalName(int sourceLine)
        {
            string name = ReadName();
            if (name.Contains('.')) throw Invalid(sourceLine, "name", name, "Invalid ZSS local name.");
            return name;
        }

        private int AllocateLocal(int sourceLine, string name)
        {
            if (localCount == 256)
                throw Invalid(sourceLine, "name", name, "ZSS allows up to 256 variables per state or function.");
            return localCount++;
        }

        private void ReadFields(Section section, char end, bool requireTrailingSeparator = false)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            SkipTrivia();
            while (!AtEnd && Current != end)
            {
                int fieldLine = line;
                string key = ReadName();
                if (!keys.Add(key) || (end == '}' && key == "type"))
                    throw Invalid(fieldLine, key, key, "Duplicate or reserved ZSS field.");
                Expect(':');
                string? controllerKind = section.Get("type")?.Text;
                bool canClearHitFilter = end == '}' && (controllerKind, key) is
                    ("reversaldef", "reversal.attr") or ("hitoverride", "attr");
                string value = ReadValue(end == '}' ? ";}" : ";]", canClearHitFilter);
                section.Fields.Add(new(key, value, path, fieldLine));
                if (!requireTrailingSeparator && Current == end) break;
                Expect(';');
                SkipTrivia();
            }
        }

        private string ReadValue(string terminators, bool allowEmpty = false)
        {
            SkipTrivia();
            int startLine = line;
            var value = new StringBuilder();
            while (!AtEnd && (!terminators.Contains(Current) || text.AsSpan(index).StartsWith(":=", StringComparison.Ordinal)))
            {
                switch (Current)
                {
                    case '"':
                        value.Append(ReadQuoted());
                        break;
                    case '#':
                        SkipComment();
                        break;
                    case ';' or '{' or '}':
                        throw Invalid(line, "syntax", Current.ToString(), $"Expected one of '{terminators}'.");
                    default:
                        value.Append(Current);
                        Advance();
                        break;
                }
            }
            string result = value.ToString().Trim();
            if (AtEnd || (!allowEmpty && result.Length == 0))
                throw Invalid(startLine, "syntax", result, "Missing ZSS value or closing delimiter.");
            return result;
        }

        private string ReadQuoted()
        {
            int start = index++;
            while (!AtEnd && Current is not ('"' or '\n')) index++;
            if (AtEnd || Current != '"')
                throw Invalid(line, "string", "", "Unclosed ZSS string.");
            index++;
            return text[start..index];
        }

        private string ReadName()
        {
            SkipTrivia();
            if (AtEnd || (!char.IsAsciiLetter(Current) && Current != '_'))
                throw Invalid(line, "syntax", Current.ToString(), "Expected a ZSS name.");
            int start = index++;
            while (!AtEnd && IsNamePart(Current)) index++;
            return text[start..index].ToLowerInvariant();
        }

        private bool TakeName(string name)
        {
            if (!IsNameAtCursor(name)) return false;
            index += name.Length;
            return true;
        }

        private bool IsNameAtCursor(string name) => text.AsSpan(index).StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
            (index + name.Length == text.Length || !IsNamePart(text[index + name.Length]));

        private static bool IsNamePart(char value) => char.IsAsciiLetterOrDigit(value) || value is '_' or '.';

        private void Expect(char token)
        {
            if (!Take(token))
                throw Invalid(line, "syntax", Current.ToString(), $"Expected '{token}' in ZSS.");
        }

        private bool Take(char token)
        {
            SkipTrivia();
            if (AtEnd || Current != token) return false;
            Advance();
            return true;
        }

        private void RequireLineEnd()
        {
            SkipHorizontalSpace();
            if (!AtEnd && Current is not ('\n' or '#'))
                throw Invalid(line, "syntax", Current.ToString(), "Expected the end of the ZSS statement line.");
        }

        private void SkipTrivia()
        {
            while (!AtEnd)
            {
                if (char.IsWhiteSpace(Current)) Advance();
                else if (Current == '#') SkipComment();
                else break;
            }
        }

        private void SkipHorizontalSpace()
        {
            while (!AtEnd && Current != '\n' && char.IsWhiteSpace(Current)) index++;
        }

        private void SkipComment()
        {
            while (!AtEnd && Current != '\n') index++;
        }

        private bool AtEnd => index >= text.Length;
        private char Current => AtEnd ? '\0' : text[index];

        private void Advance()
        {
            if (text[index++] == '\n') line++;
        }

        private StateCompileException Invalid(int sourceLine, string field, string value, string message) =>
            new(new(path, sourceLine, stateNumber, "zss", field, value, message));
    }
}
