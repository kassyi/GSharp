using System.Buffers;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the operands of one call in the C# order of evaluation and then the call over them:
/// <c>(__curius_args{&lt;A&gt;, &lt;B&gt;}.call([&amp;](auto&amp;&amp; __curius_seq_0, auto&amp;&amp; __curius_seq_1) { return f(__curius_seq_0,__curius_seq_1); }))</c>.
/// C++17 evaluates the initializers of a braced list from left to right ([dcl.init.list]/4), and a temporary made in
/// one of them lives until the end of the full expression, as it does when the operand is written in the call. A
/// temporary of a lambda body would end with its declaration, while a callee that returns by reference may still
/// return it.
/// </summary>
/// <remarks>
/// The caller calls <see cref="Next"/> before each operand, writes the operand, calls <see cref="OpenCall"/> after the
/// last one, writes the call, and disposes the writer. The helper struct is specialized for up to
/// <see cref="MaxGroup"/> operands; further operands go into a nested one, which is the last operand of its group.
/// </remarks>
internal ref struct SequencedOperands
{
    /// <summary>The most operands that one <c>__curius_args</c> holds (<c>StandardTypes.hpp</c>).</summary>
    public const int MaxGroup = 8;

    private readonly SourceWriter _writer;
    private readonly int[] _temps;
    private readonly int _count;
    private int _written;

    /// <summary>Starts the list of <paramref name="count"/> operands, at least one.</summary>
    public SequencedOperands(SourceWriter writer, int count)
    {
        _writer = writer;
        _count = count;
        _written = 0;
        _temps = ArrayPool<int>.Shared.Rent(count);
        writer.Append('(');
        AppendOpenList();
    }

    /// <summary>
    /// Starts the next operand, which the caller writes, and returns the number <c>n</c> of its parameter
    /// <c>__curius_seq_&lt;n&gt;</c>.
    /// </summary>
    public int Next(ref TranspileContext context)
    {
        _writer.AppendIf(_written > 0, ", ");
        if (StartsNestedGroup(_written))
        {
            AppendOpenList();
        }

        var temp = context.Emitter.SequenceTempCounter++;
        _temps[_written++] = temp;
        return temp;
    }

    /// <summary>
    /// Ends the list and starts the call over the operands, up to <c>return </c>. <paramref name="returnType"/> is the
    /// return type of the lambda, as for <see cref="EvaluationOrder.GetReturnType"/>.
    /// </summary>
    public readonly void OpenCall(string? returnType)
    {
        for (var group = GroupCount; group > 0; group--)
        {
            _writer.Append('}');
        }

        _writer.Append(".call([&](");
        for (var operand = 0; operand < _count; operand++)
        {
            _writer.AppendIf(operand > 0, ", ");
            if (StartsNestedGroup(operand))
            {
                _writer.Append($"auto&& {CuriusInternalNames.Lowering.SequenceRest}");
                AppendBodyStart(returnType);
                _writer.Append($"{CuriusInternalNames.Lowering.SequenceRest}.call([&](");
            }

            _writer.Append("auto&& ");
            EvaluationOrder.AppendTempName(_writer, _temps[operand]);
        }

        AppendBodyStart(returnType);
    }

    /// <summary>Ends the call.</summary>
    public readonly void Dispose()
    {
        for (var group = GroupCount; group > 0; group--)
        {
            _writer.Append("; })");
        }

        _writer.Append(')');
        ArrayPool<int>.Shared.Return(_temps);
    }

    // A group that is not the last one holds MaxGroup - 1 operands and the next group
    private readonly int GroupCount => 1 + (Math.Max(0, _count - 2) / (MaxGroup - 1));

    private readonly bool StartsNestedGroup(int operand) =>
        operand > 0 && operand % (MaxGroup - 1) == 0 && operand < _count - 1;

    private readonly void AppendOpenList() => _writer.Append(CuriusInternalNames.Prelude.SequencedArguments).Append('{');

    private readonly void AppendBodyStart(string? returnType)
    {
        _writer.Append(')');
        if (returnType != null)
        {
            _writer.Append($" -> {returnType}");
        }

        _writer.Append(" { return ");
    }
}
