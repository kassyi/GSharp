using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.Calls;

/// <summary>
/// Provides shared logic for handling 'ref', 'out', and pointer semantics in the AST.
/// </summary>
internal static class RefSyntaxHelper
{
    /// <summary>
    /// Determines whether the given expression requires an address-of operator (&amp;) when passed as a pointer or reference argument.
    /// Returns false if the expression is already a pointer.
    /// </summary>
    /// <remarks>
    /// By-reference parameters (<c>ref</c>, <c>out</c>, <c>in</c>, <c>ref readonly</c>) and ref locals are emitted
    /// dereferenced as <c>(*x)</c> by <see cref="RoslynToCudaVisitor.VisitIdentifierName"/>, so they still require
    /// <c>&amp;</c> to recover the pointer (<c>&amp;(*x)</c>).
    /// </remarks>
    public static bool NeedsAddressOf(ExpressionSyntax expression, SemanticModel semanticModel) =>
        semanticModel.GetTypeSymbol(expression) is not IPointerTypeSymbol;

    /// <summary>
    /// Transpiles the given expression as a reference/pointer argument, automatically appending the address-of operator if needed,
    /// or wrapping a temporary rvalue in <c>__curius_temp_address</c>.
    /// </summary>
    public static void TranspileAsByRefArgument(ref TranspileContext context, ExpressionSyntax expression)
    {
        if (DiscardOutArgument.TryAppend(expression, ref context))
        {
            return;
        }

        var semanticModel = context.Query.SemanticModel;

        // The operand of a ref expression is the variable that the reference is bound to, also when that is a pointer
        // (ref int* r = ref p): the reference is the address of the pointer, not the pointer
        if (!NeedsAddressOf(expression, semanticModel) && expression.Parent is not RefExpressionSyntax)
        {
            context.Visitor.Visit(expression);
            return;
        }

        // An element of an [InlineArray] value (holder.Cells[0] with Cells a property) classifies as C++ storage, but in
        // C# it is a value: the callee receives a copy, not the location
        if (NamesLocation(expression, semanticModel) && !NeedsTemporaryValueCopy(expression, semanticModel))
        {
            // A SharedMemory<T> field is the T* itself (StructMemberEmitter), so its address is the T** that a
            // reference to it is (#2406)
            context.Emitter.Writer.Append("&");
            context.Visitor.Visit(expression);
            return;
        }

        // An auto-property (emitted as its backing field) or a conditional / assignment expression (or member chain on one)
        // is a C++ lvalue even though it is a C# value, so copy it into a temporary rather than aliasing it (#999).
        // So does a variable that C# converts to a type with the same C++ spelling, by a cast or implicitly (#2783).
        AppendTempAddress(ref context, expression, semanticModel,
            NeedsTemporaryValueCopy(expression, semanticModel) || IsConvertedVariable(expression, semanticModel));
    }

    /// <summary>
    /// Whether <paramref name="expression"/>, an argument passed by reference, names the location that the callee
    /// receives; otherwise it is a value, which the callee receives in a temporary.
    /// </summary>
    public static bool NamesLocation(ExpressionSyntax expression, SemanticModel semanticModel) =>
        HasExplicitRefSyntax(expression) || IsCppLValue(expression, semanticModel);

    // Whether the value of expression is a variable after a conversion: (int)x, or a nint passed to an in long. Where
    // the two types have one C++ type, the C++ expression can be the variable itself, so the value needs a copy
    private static bool IsConvertedVariable(ExpressionSyntax expression, SemanticModel model)
    {
        var current = UnwrapValueWrappers(expression);
        while (current is CastExpressionSyntax cast)
        {
            current = UnwrapValueWrappers(cast.Expression);
        }

        return ClassifyStorage(current, model) is not CppLocation.None;
    }

    /// <summary>
    /// Emits <c>__curius_temp_address&lt;T&gt;(...)</c> for <paramref name="expression"/>, copying through
    /// <c>__curius_value_copy&lt;T&gt;(...)</c> when <paramref name="forceValueCopy"/> is <see langword="true"/> so a
    /// C++ lvalue does not alias underlying storage.
    /// </summary>
    public static void AppendTempAddress(ref TranspileContext context, ExpressionSyntax expression,
        SemanticModel semanticModel, bool forceValueCopy)
    {
        context.Emitter.Writer.Append(CuriusInternalNames.Prelude.TempAddress);
        AppendTempAddressTypeArgument(ref context, expression, semanticModel);
        using (context.Emitter.Writer.Parentheses())
        {
            if (forceValueCopy && IsDeducedDelegate(expression, semanticModel, ref context))
            {
                // A closure has no type to name, so the helper copies it by deduction; the callee reads the delegate that
                // the argument held, not the variable that a later write of the call changes
                context.Emitter.Writer.Append(CuriusInternalNames.Prelude.DelegateCopy);
                using (context.Emitter.Writer.Parentheses())
                {
                    context.Visitor.Visit(expression);
                }
            }
            else if (forceValueCopy)
            {
                context.Emitter.Writer.Append(CuriusInternalNames.Prelude.ValueCopy);
                AppendTempAddressTypeArgument(ref context, expression, semanticModel);
                using (context.Emitter.Writer.Parentheses())
                {
                    context.Visitor.Visit(expression);
                }
            }
            else
            {
                context.Visitor.Visit(expression);
            }
        }
    }

    /// <summary>
    /// Transpiles an operand of an operator macro passed by reference.
    /// Uses the backing field storage address for auto-properties (<see cref="CppLocation.AutoPropertyStorage"/>)
    /// to preserve aliasing without defensive copies.
    /// </summary>
    public static void TranspileAsOperatorOperand(ref TranspileContext context, ExpressionSyntax expression)
    {
        var semanticModel = context.Query.SemanticModel;
        if (!NeedsAddressOf(expression, semanticModel))
        {
            context.Visitor.Visit(expression);
            return;
        }

        if (HasExplicitRefSyntax(expression) || ClassifyLocation(expression, semanticModel) is not CppLocation.None)
        {
            context.Emitter.Writer.Append("&");
            context.Visitor.Visit(expression);
            return;
        }

        context.Emitter.Writer.Append(CuriusInternalNames.Prelude.TempAddress);
        AppendTempAddressTypeArgument(ref context, expression, semanticModel);
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(expression);
        }
    }

    private static bool HasExplicitRefSyntax(ExpressionSyntax expression) =>
        expression.Parent is ArgumentSyntax
        {
            RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword
        } or RefExpressionSyntax;

    private static TypeInfo GetSafeTypeInfo(ExpressionSyntax expression, SemanticModel semanticModel) =>
        semanticModel.TryGetOriginalNode(expression, out var original, out var originalModel)
            ? originalModel.GetTypeInfo(original)
            : default;

    // __curius_value_copy<T> needs the type that a delegate spelled 'auto' lacks
    private static bool IsDeducedDelegate(ExpressionSyntax expression, SemanticModel semanticModel, ref TranspileContext context)
    {
        var typeInfo = GetSafeTypeInfo(expression, semanticModel);
        return (typeInfo.ConvertedType ?? typeInfo.Type) is { TypeKind: TypeKind.Delegate } type &&
               CppTypeWriter.IsSpelledAsAuto(context.Emitter.Dialect, type);
    }

    private static void AppendTempAddressTypeArgument(ref TranspileContext context, ExpressionSyntax expression,
        SemanticModel semanticModel)
    {
        var typeInfo = GetSafeTypeInfo(expression, semanticModel);
        var targetType = typeInfo.ConvertedType ?? typeInfo.Type;
        if (targetType is null or IErrorTypeSymbol { TypeKind: TypeKind.Error })
        {
            return;
        }

        // A delegate that the dialect spells 'auto' (a closure on the device) has no name to write: the argument deduces it
        if (targetType.TypeKind == TypeKind.Delegate && CppTypeWriter.IsSpelledAsAuto(context.Emitter.Dialect, targetType))
        {
            return;
        }

        using (context.Emitter.Writer.InlineScope("<", ">"))
        {
            if (targetType is ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method } methodTypeParam)
            {
                CppNameResolver.AppendSymbolName(methodTypeParam, ref context);
            }
            else
            {
                // A SharedMemory<T> temporary is the T* that a local holds (#2406)
                context.Emitter.Dialect.AppendType(ref context, targetType);
            }
        }
    }

    /// <summary>
    /// Classifies whether <paramref name="expression"/> is an actual storage location in C++ (<see cref="CppLocation.Storage"/>),
    /// an auto-property backing field (<see cref="CppLocation.AutoPropertyStorage"/>), or an rvalue (<see cref="CppLocation.None"/>).
    /// </summary>
    public static CppLocation ClassifyLocation(ExpressionSyntax expression, SemanticModel model)
    {
        return IsConverted(expression, model) ? CppLocation.None : ClassifyStorage(expression, model);
    }

    /// <summary>
    /// <see cref="ClassifyLocation"/> of <paramref name="expression"/> itself, whatever C# converts its value to: the
    /// receiver of a <c>GetPinnableReference</c> that a <c>fixed</c> statement calls, whose value C# converts to the
    /// pointer.
    /// </summary>
    public static CppLocation ClassifyStorage(ExpressionSyntax expression, SemanticModel model)
    {
        // x! is the variable x in C# as well
        return expression.UnwrapParenthesesAndNullForgiving() switch
        {
            DeclarationExpressionSyntax => CppLocation.Storage,
            ThisExpressionSyntax => CppLocation.Storage,
            // [WHY] A condition temporary declared by lowering has no symbol; in C++ it is a local variable or context
            // field (not a temporary rvalue), so passing it by reference takes its address directly.
            IdentifierNameSyntax identifier when model.GetSymbol(identifier) is null &&
                                                 LoweringTempNames.IsConditionTemp(identifier.Identifier.ValueText) =>
                CppLocation.Storage,
            // [WHY] A reference temporary declared by lowering has no symbol either; its name is the pointed-to
            // location, so passing it by reference takes the address of that location, not of a copy.
            IdentifierNameSyntax identifier when RefLocals.IsCompilerMade(identifier) => CppLocation.Storage,
            // [WHY] The Value of the copy that a null-conditional access on a Nullable<S> makes has no symbol either;
            // it is a field of a C++ local, so a call may take its address and change it, as C# changes the copy.
            IdentifierNameSyntax identifier when ConditionalReceiverValue.Is(identifier) => CppLocation.Storage,
            IdentifierNameSyntax identifier => ClassifySymbol(model.GetSymbol(identifier) ?? model.GetDeclaredSymbol<ISymbol>(identifier)),
            MemberAccessExpressionSyntax access => ClassifyMemberAccess(access, model),
            ElementAccessExpressionSyntax element => ClassifyElementAccess(element, model),
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } => CppLocation.Storage,
            ConditionalExpressionSyntax { WhenTrue: RefExpressionSyntax } or ConditionalExpressionSyntax { WhenFalse: RefExpressionSyntax } => CppLocation.Storage,
            InvocationExpressionSyntax invocation => ClassifyInvocation(invocation, model),
            var keyword when FieldKeywordExpression.TryGetBackingField(keyword, model, out var backingField) =>
                ClassifySymbol(backingField),
            _ => CppLocation.None
        };
    }

    private static bool IsConverted(ExpressionSyntax expression, SemanticModel model)
    {
        var typeInfo = GetSafeTypeInfo(expression, model);
        return typeInfo.Type != null &&
               typeInfo.ConvertedType != null &&
               !typeInfo.Type.IsEqualTo(typeInfo.ConvertedType);
    }

    private static CppLocation ClassifyMemberAccess(MemberAccessExpressionSyntax access, SemanticModel model)
    {
        if (access.IsKind(SyntaxKind.PointerMemberAccessExpression))
        {
            return CppLocation.Storage;
        }

        var symbol = model.GetSymbol(access) ??
                     model.GetSymbol(access.Name) ??
                     model.GetDeclaredSymbol<ISymbol>(access.Name);
        var memberLoc = ClassifySymbol(symbol);
        if (memberLoc == CppLocation.None)
        {
            return CppLocation.None;
        }

        if (access.Expression.UnwrapParentheses() is ThisExpressionSyntax ||
            model.GetTypeSymbol(access.Expression) is not { IsValueType: true })
        {
            return memberLoc;
        }

        var receiverLoc = ClassifyLocation(access.Expression, model);
        return WeakerOf(memberLoc, receiverLoc);
    }

    private static CppLocation WeakerOf(CppLocation a, CppLocation b)
    {
        if (a == CppLocation.None || b == CppLocation.None)
        {
            return CppLocation.None;
        }

        if (a == CppLocation.AutoPropertyStorage || b == CppLocation.AutoPropertyStorage)
        {
            return CppLocation.AutoPropertyStorage;
        }

        return CppLocation.Storage;
    }

    private static CppLocation ClassifySymbol(ISymbol? symbol) =>
        symbol switch
        {
            ILocalSymbol { IsConst: false } or IParameterSymbol => CppLocation.Storage,
            IFieldSymbol { IsConst: false, IsStatic: false } => CppLocation.Storage,
            IPropertySymbol { RefKind: RefKind.Ref or RefKind.RefReadOnly } => CppLocation.Storage,
            IPropertySymbol { ContainingType: INamedTypeSymbol containingType } property
                when EmittedUserTypes.IsEmittedUserType(containingType) &&
                     !StructAbiMembers.HasAccessorFunctions(property) =>
                CppLocation.AutoPropertyStorage,
            _ => CppLocation.None
        };

    private static CppLocation ClassifyElementAccess(ElementAccessExpressionSyntax element, SemanticModel model)
    {
        if (model.GetSymbol(element) is IPropertySymbol indexer)
        {
            return indexer.RefKind is RefKind.Ref or RefKind.RefReadOnly ? CppLocation.Storage : CppLocation.None;
        }

        return CppLocation.Storage;
    }

    private static CppLocation ClassifyInvocation(InvocationExpressionSyntax invocation, SemanticModel model) =>
        model.GetSymbol(invocation) is IMethodSymbol { RefKind: RefKind.Ref or RefKind.RefReadOnly }
            ? CppLocation.Storage
            : CppLocation.None;

    // Whether the C++ expression that RoslynToCudaVisitor emits for an un-modified argument is an lvalue of the target
    // parameter type whose address '&' can take directly
    public static bool IsCppLValue(ExpressionSyntax expression, SemanticModel semanticModel) =>
        ClassifyLocation(expression, semanticModel) is CppLocation.Storage;

    /// <summary>
    /// Whether <paramref name="expression"/> is an auto-property (or a field/property chain on an auto-property) that Curius
    /// emits as a C++ lvalue backing field, even though in C# it is a value returned by the property getter (#999).
    /// </summary>
    public static bool IsAutoPropertyOrMemberOfAutoProperty(ExpressionSyntax expression, SemanticModel semanticModel) =>
        ClassifyLocation(expression, semanticModel) is CppLocation.AutoPropertyStorage;

    /// <summary>
    /// Whether <paramref name="expression"/>, a C# value/rvalue, emits as a C++ lvalue (an auto-property or member
    /// chain on one, a non-variable inline array element access, or a conditional or assignment expression or member
    /// chain on one) and must therefore be copied into a temporary before taking its address.
    /// </summary>
    public static bool NeedsTemporaryValueCopy(ExpressionSyntax expression, SemanticModel semanticModel)
    {
        // A C# variable is its own location, whatever supplies it: (flag ? a : b)[0] is an element of an array, so a
        // conditional under it is not a value to copy. x! has no operation of its own, so its operand is asked
        if (semanticModel.GetSafeOperation(expression.UnwrapParenthesesAndNullForgiving()).IsVariable())
        {
            return false;
        }

        if (IsAutoPropertyOrMemberOfAutoProperty(expression, semanticModel))
        {
            return true;
        }

        var current = UnwrapValueWrappers(expression);
        while (current is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax)
        {
            if (current is MemberAccessExpressionSyntax access)
            {
                current = UnwrapValueWrappers(access.Expression);
            }
            else if (current is ElementAccessExpressionSyntax element)
            {
                if (IsAutoPropertyOrMemberOfAutoProperty(element.Expression, semanticModel))
                {
                    return true;
                }

                // [WHY] An element of a non-variable [InlineArray] (such as MakeBuf(10)[0]) calls C++ operator[]
                // returning S&, which would dangle under auto&& and fail T&& deduction in __curius_temp_mutable_address.
                if (semanticModel.GetTypeSymbol(element.Expression) is { } receiverType &&
                    receiverType.HasAttribute(KnownAttributes.InlineArray))
                {
                    var isInlineArrayVar = semanticModel.GetSafeOperation(element) is IInlineArrayAccessOperation inlineArray
                        ? inlineArray.Instance.IsVariable()
                        : ClassifyLocation(element.Expression, semanticModel) is CppLocation.Storage;
                    if (!isInlineArrayVar)
                    {
                        return true;
                    }
                }

                current = UnwrapValueWrappers(element.Expression);
            }
        }

        // A ref conditional (c ? ref a : ref b) is a C# variable, the one of its branches, so a member chain on it is
        // that variable's location, not a value to copy
        return current is ConditionalExpressionSyntax { WhenTrue: not RefExpressionSyntax } or AssignmentExpressionSyntax;
    }

    // Strips (x), x! and checked(x), which have the value of x
    private static ExpressionSyntax UnwrapValueWrappers(ExpressionSyntax expression)
    {
        while (true)
        {
            expression = expression.UnwrapParenthesesAndNullForgiving();
            if (expression is CheckedExpressionSyntax checkedExpression)
            {
                expression = checkedExpression.Expression;
                continue;
            }

            return expression;
        }
    }
}
