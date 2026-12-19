using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.MacroRules;

/// <summary>
/// Transpiles <c>Gpu.ForUnroll</c> macro loops by expanding them at compile-time and substituting the induction variable with constant literals.
/// </summary>
internal sealed class ForUnrollMacroRule : IMacroTranspilerRule
{
    public bool TryTranspile(
        InvocationExpressionSyntax invocation,
        ExpressionStatementSyntax statement,
        GpuMacroCall call,
        ref TranspileContext context)
    {
        if (call.Kind != GpuMacroKind.ForUnroll)
        {
            return false;
        }

        var args = invocation.ArgumentList.Arguments;
        if (call.GetBody(args) is not { } lambdaExpr ||
            call.GetArgument(args, call.ValueOrdinal)?.Expression is not { } startExpr ||
            call.GetArgument(args, call.ValueOrdinal + 1)?.Expression is not { } countExpr)
        {
            return false;
        }

        var hasStart = GpuCodeConstraints.TryGetMacroConstantInt(startExpr, context.Query.SemanticModel, out var start);
        var hasCount = GpuCodeConstraints.TryGetMacroConstantInt(countExpr, context.Query.SemanticModel, out var count);
        if (!hasStart || !hasCount)
        {
            FailIfNotConstant(hasStart, startExpr, "start", ref context);
            FailIfNotConstant(hasCount, countExpr, "count", ref context);
            return false;
        }

        if (!MacroTranspilerHelper.TryBeginMacroScope(invocation, lambdaExpr, call, args, ref context,
                TypeConstants.GpuMacros.ForUnroll, out var macroScope))
        {
            return false;
        }

        using var scopeDisposer = macroScope;

        context.Emitter.Writer.AppendLine($"// [GpuUnroll] start={start}, count={count}");

        // [WHY] Unrolls the loop at C# source transpilation time by substituting the loop induction variable with literal constants, eliminating runtime branching in the GPU kernel.
        var intType = context.Query.SemanticModel.Compilation.GetSpecialType(SpecialType.System_Int32);
        for (var i = start; i < start + count; i++)
        {
            // A negative index is parenthesized ((-2)), and its labels spell the sign as a letter (_Unroll_m2). In a nested
            // Gpu.ForUnroll the suffix is added after the outer one (_Unroll_1_Unroll_0), so each copy of the inner body has
            // a label of its own in the function-scoped C++ labels
            var iterationCookie = context.Emitter.PushOverrideScope(
                macroScope.ParamName,
                new OverrideValue(ConstexprLiteral.FormatCppConstant(intType, i)),
                macroScope.ParamSymbol
            );
            var oldSuffix = context.Emitter.LabelSuffix;
            context.Emitter.LabelSuffix = oldSuffix + (i < 0
                ? "_Unroll_m" + (-(long)i).ToString(CultureInfo.InvariantCulture)
                : "_Unroll_" + i.ToString(CultureInfo.InvariantCulture));
            try
            {
                MacroTranspilerHelper.EmitUnrolledBody(ref context, lambdaExpr.Body);
            }
            finally
            {
                context.Emitter.LabelSuffix = oldSuffix;
                context.Emitter.PopOverrideScope(iterationCookie);
            }
        }

        return true;
    }

    private static void FailIfNotConstant(bool isConstant, ExpressionSyntax argument, string parameterName,
        ref TranspileContext context)
    {
        if (!isConstant)
        {
            context.Reporter.Fail(CuriusDiagnostics.MacroArgumentMustBeConstant, argument, parameterName,
                TypeConstants.GpuMacros.ForUnroll);
        }
    }
}
