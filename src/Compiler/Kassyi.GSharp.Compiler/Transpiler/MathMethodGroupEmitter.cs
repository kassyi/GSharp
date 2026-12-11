using Kassyi.GSharp.Compiler.Analysis;
using Kassyi.GSharp.Compiler.Analysis.Checks;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Transpiler.Rules.InvocationRules;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Writes <c>Math.DivRem</c> (<c>int</c> and <c>long</c>, with the <c>out</c> argument) and <c>Math.Sign</c> of a
/// <c>float</c> or <c>double</c> named as a method group, as a lambda that calls the Prelude function with its place
/// (#2124 (Math.DivRem, BigMul, MaxMagnitude, MinMagnitude, CopySign, ILogB and Math.Sign of float and double have no
/// device mapping)): <c>Func&lt;double, int&gt; f = Math.Sign;</c> gives
/// <c>+[](double x) -&gt; int { return __gsharp_sign_f64(x, site); }</c>.
/// </summary>
/// <remarks>
/// <para>
/// A call of these members is written by <see cref="MathDivRemTranspilerRule"/> and <see cref="MathSignFloatTranspilerRule"/>,
/// which add the place of the error to the call. A method group does not reach them, and the Prelude functions take that
/// place as a template argument, so the name of the function alone cannot be converted to a delegate. The lambda has the
/// place, and a delegate call through it checks as a direct call does. The divisor check is always kept: the operands of
/// a delegate call are not known where the method group is named.
/// </para>
/// <para>
/// The lambda captures nothing (the place is a constant) and names its parameter and return types, so the unary
/// <c>+</c> turns it into a plain function pointer, the type that the method group of an ordinary static device function
/// has. A variable that holds it (<c>auto</c> on the GPU) can then be assigned another method group, and the two arms of
/// <c>?:</c> have one type, which two generic closures (<c>[&amp;](auto x)</c>) never have.
/// </para>
/// </remarks>
internal static class MathMethodGroupEmitter
{
    /// <summary>
    /// Whether <see cref="TryAppend"/> can write <paramref name="method"/> named as a method group: <c>Math.DivRem</c>
    /// with the <c>out</c> argument and <c>Sign</c> of a <c>float</c> or <c>double</c>. Any other mapped <c>Math</c>
    /// member named as a method group is GSH0003.
    /// </summary>
    public static bool CanWrite(IMethodSymbol method) =>
        MathDivRemTranspilerRule.Claims(method) || MathSignFloatTranspilerRule.Claims(method);

    /// <summary>
    /// Writes the lambda when <paramref name="node"/> names such a method without calling it.
    /// </summary>
    /// <returns>Whether it wrote the lambda.</returns>
    public static bool TryAppend(ExpressionSyntax node, ISymbol? symbol, ref TranspileContext context)
    {
        if (symbol is not IMethodSymbol method ||
            !MethodGroupReference.Is(node, context.Query.SemanticModel))
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        if (MathDivRemTranspilerRule.Claims(method))
        {
            var site = ArrayNullCheckEmitter.PlanSite(node, null, DivisorCheck.Message, DivisorCheck.TrapKind,
                ref context);
            var type = method.Parameters[0].Type;
            writer.Append("+[](");
            context.Emitter.Dialect.AppendType(ref context, type);
            writer.Append(" a,");
            context.Emitter.Dialect.AppendType(ref context, method.Parameters[1].Type);
            writer.Append(" b,");
            context.Emitter.Dialect.AppendType(ref context, method.Parameters[2].Type);
            writer.Append("* r)->");
            context.Emitter.Dialect.AppendType(ref context, method.ReturnType);
            writer.Append("{return ");
            writer.Append(type.SpecialType == SpecialType.System_Int64
                ? GSharpInternalNames.IntegerSemantics.DivRemOutInt64
                : GSharpInternalNames.IntegerSemantics.DivRemOutInt32);
            writer.Append("(a,b,r");
            NullCheckSiteWriter.AppendSiteArgument(writer, site);
            writer.Append(");}");
            return true;
        }

        if (MathSignFloatTranspilerRule.Claims(method))
        {
            var site = MathSignFloatTranspilerRule.PlanSite(node, ref context);
            writer.Append("+[](");
            context.Emitter.Dialect.AppendType(ref context, method.Parameters[0].Type);
            writer.Append(" x)->");
            context.Emitter.Dialect.AppendType(ref context, method.ReturnType);
            writer.Append("{return ");
            writer.Append(method.Parameters[0].Type.SpecialType == SpecialType.System_Single
                ? GSharpInternalNames.IntegerSemantics.SignSingle
                : GSharpInternalNames.IntegerSemantics.SignDouble);
            writer.Append("(x,");
            NullCheckSiteWriter.AppendSite(writer, site);
            writer.Append(");}");
            return true;
        }

        return false;
    }
}
