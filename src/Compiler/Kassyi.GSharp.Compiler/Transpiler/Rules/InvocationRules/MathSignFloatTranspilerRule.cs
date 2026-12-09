using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.ErrorSites;

namespace Kassyi.GSharp.Compiler.Transpiler.Rules.InvocationRules;

/// <summary>
/// Writes <c>Math.Sign</c> of a <c>float</c> or <c>double</c> as a call of a Prelude function that throws
/// <see cref="ArithmeticException"/> for NaN, as .NET does (#2124 (Math.DivRem, BigMul, MaxMagnitude, MinMagnitude,
/// CopySign, ILogB and Math.Sign of float and double have no device mapping)): <c>__gsharp_sign_f64(x, site)</c>. The
/// native CPU build and the checked CUDA build test for NaN; the release CUDA build does not (semantics charter
/// section 3), and a NaN gives 0 there.
/// </summary>
/// <remarks>
/// The site records the exception type and the text of the throw (<c>GSharpErrorCode::Throw</c>), as the site of a
/// <c>throw new ArithmeticException(...)</c> does, so the host builds the exception from it.
/// </remarks>
internal sealed class MathSignFloatTranspilerRule : IInvocationTranspilerRule
{
    // The text of the error, as .NET words the ArithmeticException of Math.Sign (SR.Arithmetic_NaN)
    private const string Message = "Function does not accept floating point Not-a-Number values.";

    /// <summary>Whether <paramref name="symbol"/> is a <c>float</c> or <c>double</c> overload of <c>Sign</c>.</summary>
    public static bool Claims(IMethodSymbol symbol) => InvocationRuleClaims.ClaimsMathSignFloat(symbol);

    /// <inheritdoc />
    public bool TryTranspile(InvocationExpressionSyntax node, ref TranspileContext context, IMethodSymbol symbol)
    {
        if (!Claims(symbol) || node.ArgumentList.Arguments is not [var argument])
        {
            return false;
        }

        var parameterType = symbol.Parameters[0].Type;
        var site = PlanSite(node, ref context);

        var writer = context.Emitter.Writer;
        writer.Append(parameterType.SpecialType == SpecialType.System_Single
            ? GSharpInternalNames.IntegerSemantics.SignSingle
            : GSharpInternalNames.IntegerSemantics.SignDouble);
        using (writer.Parentheses())
        {
            ArithmeticConversionsEmitter.AppendArgument(argument, parameterType, ref context);
            writer.Append(',');
            NullCheckSiteWriter.AppendSite(writer, site);
        }

        return true;
    }

    /// <summary>
    /// The place of the NaN error of the call or method group at <paramref name="node"/>: the entry of the error site
    /// table that records the exception type and the text, or the text with the place when there is no table (a device
    /// function).
    /// </summary>
    internal static NullCheckSite PlanSite(SyntaxNode node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if ((context.Emitter.ErrorSites ?? context.Emitter.ThrowSites) is { } table &&
            model.Compilation.GetTypeByMetadataName("System.ArithmeticException") is { } exception &&
            ThrowTranspiler.TryClrName(exception, out var clrName))
        {
            return new NullCheckSite(
                table.RegisterThrow(node, model, context.Emitter.CurrentMemberName ?? "",
                    new ThrownException(clrName, Message)),
                "");
        }

        // A device function has no table: the message names the place
        return new NullCheckSite(0u, Message + NullCheckSiteWriter.PlaceSeparator + SourcePlace.Format(model, node));
    }
}
