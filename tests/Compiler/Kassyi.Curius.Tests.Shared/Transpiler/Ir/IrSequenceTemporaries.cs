#nullable enable
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Sequencing;
using Kassyi.Curius.Compiler.Marshaling;
using Kassyi.Curius.Compiler.Transpiler;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>How a temporary of a sequence is declared: a reference, a deduced type or a named type.</summary>
internal enum IrSequenceDeclarationForm
{
    Ref,
    Deduced,
    Named
}

/// <summary>
/// The temporaries of the sequences of one method, as the syntax path writes them (from the C++ text) or as the IR
/// holds them: the first temporary of each sequence in the order they are spelled, and every declaration by number.
/// </summary>
/// <param name="Firsts">The number of the first temporary of each sequence, in the order the sequences appear.</param>
/// <param name="Declarations">Each declared temporary by its number, with how it is declared.</param>
/// <param name="OtherLambdas">The immediately invoked lambdas that do not begin with a temporary, and the calls on an
/// aligned copy of an unaligned receiver, whose lambda also declares the copy (the IR does not write them).</param>
/// <remarks>
/// The operands of a call are written as a braced list (<c>__curius_args{&lt;A&gt;, &lt;B&gt;}.call([&amp;](auto&amp;&amp;
/// __curius_seq_0, auto&amp;&amp; __curius_seq_1) ...)</c>): each is the declaration of the parameter that receives it,
/// with the form its spelling shows.
/// </remarks>
internal sealed record IrSequenceTemporaries(
    ImmutableArray<int> Firsts,
    ImmutableArray<(int Number, IrSequenceDeclarationForm Form)> Declarations,
    int OtherLambdas)
{
    /// <summary>
    /// The numbers of the temporaries in the order the syntax path writes their declarations (<see cref="Declarations"/>
    /// is sorted by number); empty for the temporaries of the IR, which are numbered in declaration order.
    /// </summary>
    public ImmutableArray<int> WrittenOrder { get; init; } = [];

    /// <summary>
    /// For each declaration in the order the syntax path writes them, the numbers of the temporaries its initializer
    /// reads; empty for the temporaries of the IR.
    /// </summary>
    public ImmutableArray<ImmutableArray<int>> WrittenReads { get; init; } = [];

    private const string Lambda = "([&]()";
    private const string Temp = "__curius_seq_";
    private const string List = "__curius_args{";

    /// <summary>
    /// The temporaries of the sequences in <paramref name="method"/>, numbered as a writer numbers them.
    /// </summary>
    public static IrSequenceTemporaries Of(IrMethod method)
    {
        var numbered = IrSequenceNumbering.Of(method.Body);
        var firsts = IrNodeChildren.DescendantsAndSelf(method.Body)
            .OfType<IrSequence>()
            .Select(sequence => numbered.IndexOf(sequence.Locals[0]))
            .ToImmutableArray();
        var declarations = numbered
            .Select(static (variable, number) => (number, variable.RefKind != RefKind.None
                ? IrSequenceDeclarationForm.Ref
                : variable.DeclaredTypeForm == IrDeclaredTypeForm.Deduced
                    ? IrSequenceDeclarationForm.Deduced
                    : IrSequenceDeclarationForm.Named))
            .ToImmutableArray();
        return new IrSequenceTemporaries(firsts, declarations, 0);
    }

    /// <summary>
    /// The temporaries the syntax path declares in its native C++ (the dialect the decisions of the IR are made for)
    /// for <paramref name="declaration"/>, a device function: those of the function itself, without the struct
    /// definitions and constructors written in front of it, which are members of their own.
    /// </summary>
    public static IrSequenceTemporaries OfSyntaxPath(MethodDeclarationSyntax declaration, SemanticModel model)
    {
        var structs = new StructSourceCollector();
        var text = MethodTranspiler.GenerateCudaSource(MethodEmissionPlan.Create(declaration, model, isKernel: false),
            null, HostDialects.Cpu, out _, structs);
        foreach (var part in structs.Definitions.Concat(structs.Disposes))
        {
#pragma warning disable RS0030 // C++ text: the struct parts written in front of the function are not its own
            text = text.Replace(part.Text, string.Empty);
            text = part.DeferredText.Length > 0 ? text.Replace(part.DeferredText, string.Empty) : text;
#pragma warning restore RS0030
        }

        return Of(text);
    }

    /// <summary>The temporaries that the C++ text <paramref name="text"/> declares.</summary>
    public static IrSequenceTemporaries Of(string text)
    {
        var firsts = new List<(int At, int Number)>();
        var others = CountOf(text, CuriusInternalNames.Prelude.UnalignedCopy + "<") +
                     CountOf(text, CuriusInternalNames.Prelude.UnalignedStoreBack + "<");
        for (var at = text.IndexOf(Lambda, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(Lambda, at + Lambda.Length, StringComparison.Ordinal))
        {
            var open = text.IndexOf('{', at);
            var statement = open < 0 ? -1 : SkipSpaces(text, open + 1);
            if (statement >= 0 && Declaration(text, statement) is { } first)
            {
                firsts.Add((at, first.Number));
            }
            else
            {
                others++;
            }
        }

        var written = new List<(int At, (int Number, IrSequenceDeclarationForm Form) Declaration, ImmutableArray<int> Reads)>();
        for (var at = text.IndexOf(Temp, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(Temp, at + Temp.Length, StringComparison.Ordinal))
        {
            var start = StatementStart(text, at);
            if (text.IndexOf(Temp, start, StringComparison.Ordinal) == at && Declaration(text, start) is { } declaration)
            {
                var end = text.IndexOf(';', at);
                written.Add((at, declaration, TempsRead(text, at + Temp.Length, end < 0 ? text.Length : end)));
            }
        }

        for (var at = text.IndexOf(List, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(List, at + List.Length, StringComparison.Ordinal))
        {
            // A list inside another one that is not in parentheses holds the rest of the operands of that one
            if (at > 0 && text[at - 1] == '(')
            {
                var operands = OperandsOf(text, at);
                firsts.Add((at, operands[0].Number));
                written.AddRange(operands.Select(operand => (operand.Start,
                    (operand.Number, FormOf(text.AsSpan(operand.Start, operand.End - operand.Start))),
                    TempsRead(text, operand.Start, operand.End))));
            }
        }

        written.Sort(static (left, right) => left.At.CompareTo(right.At));
        return new IrSequenceTemporaries(firsts.OrderBy(static f => f.At).Select(static f => f.Number).ToImmutableArray(),
            written.Select(static w => w.Declaration).OrderBy(static d => d.Number).ToImmutableArray(), others)
        {
            WrittenOrder = written.Select(static w => w.Declaration.Number).ToImmutableArray(),
            WrittenReads = written.Select(static w => w.Reads).ToImmutableArray()
        };
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>The sequences in a printable form.</summary>
    public override string ToString() =>
        $"A [{string.Join(",", Firsts)}] N {Declarations.Length} D [{string.Join(",",
            Declarations.Select(static d => $"({d.Number},{d.Form})"))}]";

    /// <summary>Whether this holds the same sequences as <paramref name="other"/>.</summary>
    public bool SameAs(IrSequenceTemporaries other) =>
        Firsts.SequenceEqual(other.Firsts) && Declarations.SequenceEqual(other.Declarations);

    // The operands of the list that starts at <list>, those of the lists that hold the rest of them included, each with
    // the number of the parameter that receives it
    private static List<(int Start, int End, int Number)> OperandsOf(string text, int list)
    {
        var spans = new List<(int Start, int End)>();
        var at = list + List.Length;
        var end = AppendOperands(text, at, spans);
        var operands = new List<(int Start, int End, int Number)>();
        foreach (var (start, stop) in spans)
        {
            // The parameters follow the list in the order of the operands, in one lambda per list
            end = text.IndexOf("auto&& " + Temp, end, StringComparison.Ordinal) + "auto&& ".Length + Temp.Length;
            if (!char.IsDigit(text[end]))
            {
                end = text.IndexOf("auto&& " + Temp, end, StringComparison.Ordinal) + "auto&& ".Length + Temp.Length;
            }

            operands.Add((start, stop, NumberAt(text, ref end)));
        }

        return operands;
    }

    // Adds the operands from <at> to the brace that ends the list, and returns the position after that brace
    private static int AppendOperands(string text, int at, List<(int Start, int End)> spans)
    {
        var depth = 0;
        var start = at;
        while (true)
        {
            if (depth == 0 && at == start && string.CompareOrdinal(text, at, List, 0, List.Length) == 0)
            {
                return AppendOperands(text, at + List.Length, spans) + 1;
            }

            switch (text[at])
            {
                case '"' or '\'':
                    at = EndOfLiteral(text, at);
                    break;
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']':
                    depth--;
                    break;
                case '}' when depth > 0:
                    depth--;
                    break;
                case '}':
                    spans.Add((start, at));
                    return at + 1;
                case ',' when depth == 0 && text[at + 1] == ' ':
                    spans.Add((start, at));
                    start = at + 2;
                    at++;
                    break;
            }

            at++;
        }
    }

    // The closing quote of the literal that starts at <at>
    private static int EndOfLiteral(string text, int at)
    {
        var quote = text[at++];
        while (text[at] != quote)
        {
            at += text[at] == '\\' ? 2 : 1;
        }

        return at;
    }

    // An address is a reference, a conversion to a named type or a copy into a temporary of one is named, and any other
    // operand is deduced
    private static IrSequenceDeclarationForm FormOf(ReadOnlySpan<char> operand) =>
        operand.StartsWith("&", StringComparison.Ordinal)
            ? IrSequenceDeclarationForm.Ref
            : operand.StartsWith("static_cast<", StringComparison.Ordinal) ||
              operand.StartsWith("__curius_temp_address<", StringComparison.Ordinal)
                ? IrSequenceDeclarationForm.Named
                : IrSequenceDeclarationForm.Deduced;

    private static int NumberAt(string text, ref int at)
    {
        var number = 0;
        while (at < text.Length && char.IsDigit(text[at]))
        {
            number = (number * 10) + (text[at++] - '0');
        }

        return number;
    }

    // "<type> __curius_seq_<n> = " starting at <start>: the number and the form, or null for another statement
    private static (int Number, IrSequenceDeclarationForm Form)? Declaration(string text, int start)
    {
        var name = text.IndexOf(Temp, start, StringComparison.Ordinal);
        if (name <= start || text.IndexOfAny([';', '{', '}', '(', ')', '='], start, name - start) >= 0)
        {
            return null;
        }

        var end = name + Temp.Length;
        var number = 0;
        var digits = 0;
        while (end < text.Length && char.IsDigit(text[end]))
        {
            number = (number * 10) + (text[end] - '0');
            end++;
            digits++;
        }

        if (digits == 0 || string.CompareOrdinal(text, end, " = ", 0, 3) != 0)
        {
            return null;
        }

        var type = text.AsSpan(start, name - start);
        while (type.Length > 0 && char.IsWhiteSpace(type[^1]))
        {
            type = type[..^1];
        }

        if (type is "return" or "")
        {
            return null;
        }

        var form = type is "auto&&"
            ? IrSequenceDeclarationForm.Ref
            : type is "auto"
                ? IrSequenceDeclarationForm.Deduced
                : IrSequenceDeclarationForm.Named;
        return (number, form);
    }

    // The numbers of the temporaries that the text from <from> to <end> reads
    private static ImmutableArray<int> TempsRead(string text, int from, int end)
    {
        var numbers = ImmutableArray.CreateBuilder<int>();
        for (var at = text.IndexOf(Temp, from, StringComparison.Ordinal); at >= 0 && at < end;
             at = text.IndexOf(Temp, at + Temp.Length, StringComparison.Ordinal))
        {
            var digits = at + Temp.Length;
            if (char.IsDigit(text[digits]))
            {
                numbers.Add(NumberAt(text, ref digits));
            }
        }

        return numbers.ToImmutable();
    }

    // The first character of the statement that holds <at>: after the last ';', '{' or '}' before it
    private static int StatementStart(string text, int at)
    {
        var start = at;
        while (start > 0 && text[start - 1] is not (';' or '{' or '}' or '\n'))
        {
            start--;
        }

        return SkipSpaces(text, start);
    }

    private static int SkipSpaces(string text, int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at]))
        {
            at++;
        }

        return at;
    }
}
