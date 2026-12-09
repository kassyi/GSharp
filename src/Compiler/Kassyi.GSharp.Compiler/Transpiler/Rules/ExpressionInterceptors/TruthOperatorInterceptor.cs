using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionInterceptors;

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
            FindImplicitTruthOperator(model.GetSafeOperation(expression)) is not { } truthOperator)
        {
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

    // The operator of the implicit True operation that tests the operation, looking through the implicit conversions of
    // the same expression (a struct converted to the nullable parameter of a lifted operator)
    private static IMethodSymbol? FindImplicitTruthOperator(IOperation? operation)
    {
        if (operation == null)
        {
            return null;
        }

        var parent = operation.Parent;
        while (parent is IConversionOperation { IsImplicit: true } conversion &&
               conversion.Syntax == operation.Syntax)
        {
            parent = parent.Parent;
        }

        return parent is IUnaryOperation
        {
            OperatorKind: UnaryOperatorKind.True,
            IsImplicit: true,
            OperatorMethod: { } truthOperator
        } && StructTruthOperatorEmitter.IsTruthOperator(truthOperator) &&
            EmittedUserTypes.IsEmittedUserType(truthOperator.ContainingType)
            ? truthOperator
            : null;
    }
}
