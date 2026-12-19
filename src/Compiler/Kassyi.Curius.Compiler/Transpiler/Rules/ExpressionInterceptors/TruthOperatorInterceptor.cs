using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionInterceptors;

/// <summary>
/// Writes the expression that C# tests with a user-defined <c>operator true</c> (the condition of an <c>if</c>,
/// <c>while</c>, <c>do</c>, <c>for</c> or <c>?:</c> whose type is a struct with no conversion to <c>bool</c>) as a call of
/// that operator's device function around the expression.
/// </summary>
/// <remarks>
/// [WHY] C# binds that call as a compiler-generated unary operation with no syntax of its own, over the same syntax as the
/// condition, so no rule of the syntax visitor sees it; without this interceptor the condition is written as the struct
/// itself (MSVC C2451, nvcc "expression must have bool type"). It runs before the other interceptors, so that the
/// expression is written as it always was, inside the call.
/// </remarks>
internal sealed class TruthOperatorInterceptor : IExpressionInterceptor
{
    /// <inheritdoc />
    public bool TryAppend(ExpressionSyntax expression, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        // A parenthesized condition is the same operation as its inner expression, which is wrapped instead
        if (expression is ParenthesizedExpressionSyntax ||
            context.Emitter.SuppressTruthOperatorNode == expression ||
            !StructTruthOperatorEmitter.HasTruthOperators(model.Compilation) ||
            FindEmittedTruthOperator(model.GetSafeOperation(expression)) is not { } found)
        {
            return false;
        }

        // The member of the construction that the body is emitted for, for the call and the definition alike
        var truthOperator = StructTruthOperatorEmitter.Resolve(found, context.Emitter.CurrentStructType, model.Compilation);
        if (StructTruthOperatorEmitter.FindGrownFrom(truthOperator, context.Emitter.TestedTruthOperators,
                model.Compilation) is { } earlier)
        {
            context.Reporter.Fail(CuriusDiagnostics.GenericInstantiationDoesNotTerminate, expression,
                (context.Emitter.CurrentStructType ?? earlier.ContainingType).OriginalDefinition,
                truthOperator.ContainingType.OriginalDefinition);
            return false;
        }

        if (ConstructionLimit.IsReached(truthOperator, context.Emitter.TestedTruthOperators,
                isInStruct: context.Emitter.CurrentStructType is not null))
        {
            context.Reporter.Fail(CuriusDiagnostics.GenericInstantiationDoesNotTerminate, expression,
                (context.Emitter.CurrentStructType ?? truthOperator.ContainingType).OriginalDefinition,
                truthOperator.ContainingType.OriginalDefinition);
            return false;
        }

        // The function of a struct of another assembly comes with its record, and a struct without a usable record is a
        // failure that the analyzer reports for the same operation (ImportedDeviceCodeRule)
        if (DeviceExportTable.IsOutside(truthOperator, model.Compilation))
        {
            if (ImportedStructMembers.TryFailUnusableOperator(truthOperator, expression, ref context))
            {
                return false;
            }
        }
        else
        {
            StructTruthOperatorEmitter.Use(truthOperator, ref context);
        }

        var previousSuppressed = context.Emitter.SuppressTruthOperatorNode;
        context.Emitter.SuppressTruthOperatorNode = expression;
        try
        {
            context.Emitter.Writer.Append(GlobalCppNames.GetFunctionName(truthOperator));
            using (context.Emitter.Writer.Parentheses())
            {
                context.Visitor.Visit(expression);
            }

            return true;
        }
        finally
        {
            context.Emitter.SuppressTruthOperatorNode = previousSuppressed;
        }
    }

    // The operator that tests the operation (StructTruthOperatorEmitter.FindImplicitTest), when its struct is emitted
    private static IMethodSymbol? FindEmittedTruthOperator(IOperation? operation) =>
        StructTruthOperatorEmitter.FindImplicitTest(operation) is { } truthOperator &&
        EmittedUserTypes.IsEmittedUserType(truthOperator.ContainingType)
            ? truthOperator
            : null;
}
