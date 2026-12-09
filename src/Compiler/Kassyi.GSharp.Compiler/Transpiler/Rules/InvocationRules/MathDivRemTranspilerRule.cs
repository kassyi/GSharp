using Kassyi.GSharp.Compiler.Analysis.Checks;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Rules.InvocationRules;

/// <summary>
/// Writes <c>Math.DivRem(a, b, out remainder)</c> of <c>int</c> and <c>long</c> as a call of a Prelude function that
/// checks the divisor as <c>/</c> and <c>%</c> do (#2124 (Math.DivRem, BigMul, MaxMagnitude, MinMagnitude, CopySign,
/// ILogB and Math.Sign of float and double have no device mapping)): <c>__gsharp_divrem_out_i32(a, b, &amp;r, site)</c>.
/// A zero divisor throws <see cref="DivideByZeroException"/>, and <c>MinValue / -1</c> gives <c>(MinValue, 0)</c> as the
/// GPU does, where .NET throws <see cref="OverflowException"/>. A divisor that the range analysis proves neither 0
/// nor -1 (<see cref="DivisionCheck.None"/>, the decision of <c>/</c>) calls the plain form without a site.
/// </summary>
/// <remarks>
/// The tuple overloads are not claimed: their result needs tuple expressions in device code, which GSH0003 reports.
/// The place of the call is planned as the place of a divisor check is (<see cref="DivisorCheck"/>).
/// </remarks>
internal sealed class MathDivRemTranspilerRule : IInvocationTranspilerRule
{
    /// <summary>Whether <paramref name="symbol"/> is an <c>out</c> overload of <c>Math.DivRem</c>.</summary>
    public static bool Claims(IMethodSymbol symbol) => InvocationRuleClaims.ClaimsMathDivRem(symbol);

    /// <inheritdoc />
    public bool TryTranspile(InvocationExpressionSyntax node, ref TranspileContext context, IMethodSymbol symbol)
    {
        if (!Claims(symbol))
        {
            return false;
        }

        var arguments = node.ArgumentList.Arguments;
        var matched = ArgumentMatchingHelper.MatchArgumentsToParameters(arguments, symbol);
        if (matched.Length != 3 || matched[0] is null || matched[1] is null || matched[2] is null)
        {
            return false;
        }

        var isLong = symbol.Parameters[0].Type.SpecialType == SpecialType.System_Int64;
        var check = Decide(context.Query.SemanticModel.GetSafeOperation(node));
        var site = check == DivisionCheck.None
            ? (NullCheckSite?)null
            : ArrayNullCheckEmitter.PlanSite(node, null, DivisorCheck.Message, DivisorCheck.TrapKind, ref context);

        using var sequence = EvaluationOrder.BeginCall(ref context, arguments, symbol, receiver: null,
            spillAll: !IsInParameterOrder(arguments, matched));
        var writer = context.Emitter.Writer;
        if (site is null)
        {
            writer.Append(GSharpInternalNames.IntegerSemantics.DivRemOutPlain);
            writer.Append(isLong ? "<long long>" : "<int>");
        }
        else
        {
            writer.Append(isLong
                ? GSharpInternalNames.IntegerSemantics.DivRemOutInt64
                : GSharpInternalNames.IntegerSemantics.DivRemOutInt32);
        }

        using (writer.Parentheses())
        {
            for (var i = 0; i < 3; i++)
            {
                if (i > 0)
                {
                    writer.Append(',');
                }

                sequence.AppendArgument(matched[i]!, symbol.Parameters[i], ref context, convertToParameter: true);
            }

            NullCheckSiteWriter.AppendSiteArgument(writer, site);
        }

        return true;
    }

    /// <summary>
    /// The divisor check of <paramref name="call"/>, the decision of <c>/</c> on its operands (<see cref="DivisionCheck"/>);
    /// the check is kept for a call whose operands are not known.
    /// </summary>
    internal static DivisionCheck Decide(IOperation? call) =>
        call is IInvocationOperation { Arguments: [var dividend, var divisor, _], TargetMethod: { } method }
            ? IntegerSemantics.DecideDivision(dividend.Value, divisor.Value, method.Parameters[0].Type.SpecialType)
            : DivisionCheck.Divisor;

    private static bool IsInParameterOrder(SeparatedSyntaxList<ArgumentSyntax> arguments, ArgumentSyntax?[] matched)
    {
        if (arguments.Count != matched.Length)
        {
            return false;
        }

        for (var i = 0; i < matched.Length; i++)
        {
            if (matched[i] != arguments[i])
            {
                return false;
            }
        }

        return true;
    }
}
