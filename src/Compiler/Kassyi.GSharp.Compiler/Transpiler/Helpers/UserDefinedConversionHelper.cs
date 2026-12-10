namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Emits calls to user-defined struct conversion operators (<c>implicit operator</c> and <c>explicit operator</c>),
/// which <see cref="StructConversionEmitter"/> emits as free device functions
/// (<c>__gsharp_fn_&lt;Type&gt;__op_Implicit</c> / <c>__op_Explicit</c>).
/// </summary>
internal static class UserDefinedConversionHelper
{
    /// <summary>
    /// When <paramref name="expression"/> has an implicit user-defined struct conversion in its context, emits the
    /// conversion function call around <paramref name="expression"/> and returns <see langword="true"/>.
    /// </summary>
    public static bool TryAppendImplicitConversion(ExpressionSyntax expression, ref TranspileContext context)
    {
        if (expression is ParenthesizedExpressionSyntax ||
            context.Emitter.SuppressImplicitConversionNode == expression ||
            !StructConversionEmitter.HasEmittedStructConversions(context.Query.SemanticModel.Compilation))
        {
            return false;
        }

        var model = context.Query.SemanticModel;
        if (model.GetSafeConversion(expression) is not
            {
                IsImplicit: true,
                IsUserDefined: true,
                MethodSymbol: { } conversionMethod
            })
        {
            return false;
        }

        // For a CastExpressionSyntax, GetConversion returns the cast's own conversion unless an outer implicit
        // conversion sits above the cast; CastExpressionTranspilerRule handles the cast's own conversion.
        if (expression is CastExpressionSyntax cast &&
            model.GetSymbol(cast) is IMethodSymbol castMethod &&
            conversionMethod.IsEqualTo(castMethod))
        {
            return false;
        }

        conversionMethod = SubstituteStructConversion(conversionMethod, ref context);
        if (!StructConversionEmitter.IsEmittedStructConversion(conversionMethod, model.Compilation))
        {
            return false;
        }

        var previousSuppressed = context.Emitter.SuppressImplicitConversionNode;
        context.Emitter.SuppressImplicitConversionNode = expression;
        try
        {
            AppendConversionCall(
                conversionMethod,
                expression,
                model.GetConvertedTypeSymbol(expression),
                ref context);
            return true;
        }
        finally
        {
            context.Emitter.SuppressImplicitConversionNode = previousSuppressed;
        }
    }

    /// <summary>
    /// Emits a call to <paramref name="conversion"/> on <paramref name="operand"/>, wrapping with a post-conversion to
    /// <paramref name="targetType"/> when the surrounding conversion includes a standard conversion after the
    /// user-defined operator.
    /// </summary>
    public static void AppendConversionCall(
        IMethodSymbol conversion,
        ExpressionSyntax operand,
        ITypeSymbol? targetType,
        ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        conversion = SubstituteStructConversion(conversion, ref context);

        StructOrdering.RegisterUsedStructIfApplicable(conversion.ContainingType, ref context);
        var returnType = StructTypeSubstitution.SubstituteTypeParameters(
            conversion.ReturnType,
            context.Emitter.CurrentStructType,
            compilation);
        StructOrdering.RegisterUsedStructIfApplicable(returnType, ref context);

        ITypeSymbol? paramType = null;
        var isByRefParam = false;
        if (conversion.Parameters.Length > 0)
        {
            paramType = StructTypeSubstitution.SubstituteTypeParameters(
                conversion.Parameters[0].Type,
                context.Emitter.CurrentStructType,
                compilation);
            StructOrdering.RegisterUsedStructIfApplicable(paramType, ref context);
            isByRefParam = conversion.Parameters[0].RefKind is RefKind.In or RefKind.RefReadOnlyParameter;
        }

        targetType = StructTypeSubstitution.SubstituteTypeParameters(
            targetType,
            context.Emitter.CurrentStructType,
            compilation);

        var operandType = context.Query.SemanticModel.GetTypeSymbol(operand);
        var isLifted = operandType is INamedTypeSymbol
                       {
                           OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1
                       } nullableOperand &&
                       paramType != null &&
                       !nullableOperand.IsEqualTo(paramType) &&
                       nullableOperand.TypeArguments[0].IsEqualTo(paramType);

        if (isLifted)
        {
            const string temp = GSharpInternalNames.Lowering.CoalesceTemp;
            using (context.Emitter.Writer.ImmediatelyInvokedLambda())
            {
                context.Emitter.Writer.Append($"auto {temp} = ");
                context.Visitor.Visit(operand);
                context.Emitter.Writer.AppendLine(";");

                context.Emitter.Writer.Append($"return {temp}.HasValue ? ");
                if (targetType != null)
                {
                    context.Emitter.Dialect.AppendType(ref context, targetType);
                }

                using (context.Emitter.Writer.Parentheses())
                {
                    context.Emitter.Writer.Append(GlobalCppNames.GetFunctionName(conversion));
                    using (context.Emitter.Writer.Parentheses())
                    {
                        if (isByRefParam && paramType != null)
                        {
                            context.Emitter.Writer.Append(GSharpInternalNames.Prelude.TempAddress);
                            using (context.Emitter.Writer.InlineScope("<", ">"))
                            {
                                context.Emitter.Dialect.AppendType(ref context, paramType);
                            }

                            using (context.Emitter.Writer.Parentheses())
                            {
                                context.Emitter.Writer.Append($"{temp}.Value");
                            }
                        }
                        else
                        {
                            context.Emitter.Writer.Append($"{temp}.Value");
                        }
                    }
                }

                context.Emitter.Writer.Append(" : ");
                if (targetType != null)
                {
                    context.Emitter.Dialect.AppendType(ref context, targetType);
                }

                context.Emitter.Writer.AppendLine("();");
            }

            return;
        }

        var needsOuterCast = targetType is not null and not IErrorTypeSymbol &&
                             returnType != null &&
                             !targetType.IsEqualTo(returnType);
        if (needsOuterCast && targetType != null)
        {
            if (targetType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
            {
                context.Emitter.Dialect.AppendType(ref context, targetType);
            }
            else
            {
                context.Emitter.Writer.Append("static_cast");
                using (context.Emitter.Writer.InlineScope("<", ">"))
                {
                    context.Emitter.Dialect.AppendType(ref context, targetType);
                }
            }

            using (context.Emitter.Writer.Parentheses())
            {
                AppendDirectCall(conversion, operand, paramType, isByRefParam, ref context);
            }

            return;
        }

        AppendDirectCall(conversion, operand, paramType, isByRefParam, ref context);
    }

    /// <summary>
    /// Emits a call to <paramref name="conversion"/> on the C++ local <paramref name="operand"/> (a loop variable that
    /// has no syntax node of its own): <c>__gsharp_fn_&lt;Type&gt;__op_Implicit(operand)</c>, with the operand passed
    /// by address when the operator takes it as <c>in</c>.
    /// </summary>
    public static void AppendConversionCall(IMethodSymbol conversion, string operand, ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        conversion = SubstituteStructConversion(conversion, ref context);
        StructOrdering.RegisterUsedStructIfApplicable(conversion.ContainingType, ref context);
        StructOrdering.RegisterUsedStructIfApplicable(
            StructTypeSubstitution.SubstituteTypeParameters(
                conversion.ReturnType, context.Emitter.CurrentStructType, compilation),
            ref context);

        context.Emitter.Writer.Append(GlobalCppNames.GetFunctionName(conversion));
        using (context.Emitter.Writer.Parentheses())
        {
            if (conversion.Parameters is [{ RefKind: RefKind.In or RefKind.RefReadOnlyParameter } parameter])
            {
                var paramType = StructTypeSubstitution.SubstituteTypeParameters(
                    parameter.Type, context.Emitter.CurrentStructType, compilation);
                StructOrdering.RegisterUsedStructIfApplicable(paramType, ref context);
                context.Emitter.Writer.Append(GSharpInternalNames.Prelude.TempAddress);
                using (context.Emitter.Writer.InlineScope("<", ">"))
                {
                    context.Emitter.Dialect.AppendType(ref context, paramType);
                }

                using (context.Emitter.Writer.Parentheses())
                {
                    context.Emitter.Writer.Append(operand);
                }
            }
            else
            {
                context.Emitter.Writer.Append(operand);
            }
        }
    }

    private static void AppendDirectCall(
        IMethodSymbol conversion,
        ExpressionSyntax operand,
        ITypeSymbol? paramType,
        bool isByRefParam,
        ref TranspileContext context)
    {
        context.Emitter.Writer.Append(GlobalCppNames.GetFunctionName(conversion));
        using (context.Emitter.Writer.Parentheses())
        {
            if (isByRefParam && paramType != null)
            {
                context.Emitter.Writer.Append(GSharpInternalNames.Prelude.TempAddress);
                using (context.Emitter.Writer.InlineScope("<", ">"))
                {
                    context.Emitter.Dialect.AppendType(ref context, paramType);
                }

                using (context.Emitter.Writer.Parentheses())
                {
                    context.Visitor.Visit(operand);
                }
            }
            else
            {
                context.Visitor.Visit(operand);
            }
        }
    }

    private static IMethodSymbol SubstituteStructConversion(IMethodSymbol conversion, ref TranspileContext context)
    {
        if (context.Emitter.CurrentStructType is { IsGenericType: true } currentStruct &&
            conversion.ContainingType is { IsGenericType: true } containingType &&
            !containingType.IsEqualTo(currentStruct) &&
            containingType.OriginalDefinition.IsEqualTo(currentStruct.OriginalDefinition))
        {
            foreach (var member in currentStruct.GetMembers(conversion.Name))
            {
                if (member is IMethodSymbol { MethodKind: MethodKind.Conversion } candidate &&
                    candidate.OriginalDefinition.IsEqualTo(conversion.OriginalDefinition))
                {
                    return candidate;
                }
            }
        }

        return conversion;
    }
}
