namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports the delegate forms that device code cannot represent (GSH0003). On the device a delegate is the value of its
/// initializer: a closure type of its own for each lambda, anonymous method and local function, and a function pointer
/// for a static method group. A form that needs one type for two different closures, a name for a closure type, or a
/// class (which has no device representation) in the signature has no C++ spelling, so the build of the generated code
/// would fail without a diagnostic of G#. Reported on every dialect: the CPU paths must not accept what the GPU build
/// cannot compile.
/// </summary>
/// <remarks>
/// <para>
/// A class in a delegate type (<c>Func&lt;Derived, int&gt;</c>, also named by an alias or by the name of a delegate type
/// of the user), an array or span of delegates (<c>Func&lt;int, int&gt;[]</c>, <c>Span&lt;Func&lt;int, int&gt;&gt;</c>),
/// a delegate that is reassigned, merged by <c>?:</c> or <c>??</c> from anything but static methods, a delegate local
/// without an initial value (also of a <c>for</c> statement), and a <c>ref</c> or <c>out</c> delegate parameter are
/// reported. Static methods are one type (the function pointer), so a variable that holds one and is assigned another is
/// accepted.
/// </para>
/// </remarks>
internal sealed class DelegateRepresentationRule :
    ISyntaxValidationRule<GenericNameSyntax>,
    ISyntaxValidationRule<IdentifierNameSyntax>,
    ISyntaxValidationRule<VariableDeclarationSyntax>,
    ISyntaxValidationRule<AssignmentExpressionSyntax>,
    ISyntaxValidationRule<ConditionalExpressionSyntax>,
    ISyntaxValidationRule<BinaryExpressionSyntax>,
    ISyntaxValidationRule<ParameterSyntax>,
    ISyntaxValidationRule<MemberAccessExpressionSyntax>,
    ISyntaxValidationRule<ArrayTypeSyntax>,
    ISyntaxValidationRule<ImplicitArrayCreationExpressionSyntax>,
    ISyntaxValidationRule<CollectionExpressionSyntax>,
    ISyntaxValidationRule<SwitchExpressionSyntax>,
    ISyntaxValidationRule<LiteralExpressionSyntax>,
    ISyntaxValidationRule<SimpleLambdaExpressionSyntax>,
    ISyntaxValidationRule<ParenthesizedLambdaExpressionSyntax>,
    ISyntaxValidationRule<AnonymousMethodExpressionSyntax>
{
    public static readonly DelegateRepresentationRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(GSharpDiagnostics.UnsupportedSyntax);

    private DelegateRepresentationRule()
    {
    }

    // Func<Derived, int>: a class in the type arguments of a delegate type
    public void Analyze(GenericNameSyntax node, ref ValidationContext context)
    {
        if (context.SemanticModel.GetSymbol(node) is not INamedTypeSymbol { TypeKind: TypeKind.Delegate } delegateType)
        {
            return;
        }

        var arguments = node.TypeArgumentList.Arguments;
        for (var i = 0; i < arguments.Count && i < delegateType.TypeArguments.Length; i++)
        {
            if (IsClass(delegateType.TypeArguments[i]))
            {
                context.ReportDiagnostic(
                    GSharpDiagnostics.UnsupportedSyntax,
                    arguments[i],
                    GpuCodeConstraints.ClassInDelegateType);
            }
        }
    }

    // (D)(x => 1), default(D), Func<int, D>: a delegate type named by an identifier (a delegate type of the user, or an
    // alias such as using D = Func<Derived, int>) has its classes in its signature, as Func<Derived, int> has them in its
    // type arguments. The type of a declaration or a parameter is reported there
    public void Analyze(IdentifierNameSyntax node, ref ValidationContext context)
    {
        TypeSyntax named = node.Parent is QualifiedNameSyntax qualified && qualified.Right == node ? qualified : node;
        if (!SyntaxFacts.IsInTypeOnlyContext(named) ||
            named.Parent is VariableDeclarationSyntax or ParameterSyntax ||
            context.SemanticModel.GetTypeSymbol(node) is not { TypeKind: TypeKind.Delegate } delegateType)
        {
            return;
        }

        ReportClassInSignature(delegateType, named, ref context);
    }

    // Func<int, int>[] table and Span<Func<int, int>> table (each element has a closure type of its own), and a delegate local
    // that has no initial value (the device type of the variable is the type
    // of its initializer)
    public void Analyze(VariableDeclarationSyntax node, ref ValidationContext context)
    {
        var type = context.SemanticModel.GetTypeSymbol(node.Type);
        if (type is IArrayTypeSymbol { ElementType.TypeKind: TypeKind.Delegate } || IsSpanOfDelegates(type))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node.Type, GpuCodeConstraints.ArrayOfDelegates);
            return;
        }

        // A local of a declaration statement or of the declaration of a for statement (for (Func<int, int> f; ; ))
        if (type is not { TypeKind: TypeKind.Delegate } ||
            node.Parent is not (LocalDeclarationStatementSyntax or ForStatementSyntax))
        {
            return;
        }

        ReportClassInSignature(type, node.Type, ref context);

        foreach (var variable in node.Variables)
        {
            if (variable.Initializer is null)
            {
                context.ReportDiagnostic(
                    GSharpDiagnostics.UnsupportedSyntax,
                    variable,
                    GpuCodeConstraints.DelegateWithoutInitialValue);
            }
        }
    }

    // f = x => x, f ??= g: another closure cannot be assigned to the closure type of f. A variable that holds a static
    // method (a function pointer) takes another static method
    public void Analyze(AssignmentExpressionSyntax node, ref ValidationContext context)
    {
        var model = context.SemanticModel;
        if (!node.IsKind(SyntaxKind.SimpleAssignmentExpression) && !node.IsKind(SyntaxKind.CoalesceAssignmentExpression) ||
            model.GetTypeSymbol(node.Left) is not { TypeKind: TypeKind.Delegate })
        {
            return;
        }

        // A field or property that holds a delegate is an escape out of the kernel (GSH0065), not a reassigned local
        if (model.GetSymbol(node.Left.UnwrapParentheses()) is IFieldSymbol or IPropertySymbol)
        {
            return;
        }

        // p ??= g tests p for null as a Nullable<T>, which a closure and a function pointer are not: reported like ??
        if (!node.IsKind(SyntaxKind.CoalesceAssignmentExpression) &&
            HoldsOnlyStaticMethods(node.Left, model) && IsStaticMethodValue(node.Right, model))
        {
            return;
        }

        if (IsReportedAtDeclaration(node.Left, model))
        {
            return;
        }

        context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.ReassignedDelegate);
    }

    // c ? x => 1 : x => 2: the two closures have two types
    public void Analyze(ConditionalExpressionSyntax node, ref ValidationContext context)
    {
        var model = context.SemanticModel;
        // A conditional of two lambdas has no type of its own: it takes the delegate type it converts to
        if (model.GetConvertedTypeSymbol(node) is not { TypeKind: TypeKind.Delegate } ||
            (IsStaticMethodValue(node.WhenTrue, model) && IsStaticMethodValue(node.WhenFalse, model)))
        {
            return;
        }

        context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.ReassignedDelegate);
    }

    // f ?? g
    public void Analyze(BinaryExpressionSyntax node, ref ValidationContext context)
    {
        if (node.IsKind(SyntaxKind.CoalesceExpression) &&
            context.SemanticModel.GetTypeSymbol(node) is { TypeKind: TypeKind.Delegate })
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.ReassignedDelegate);
        }
    }

    // ref Func<int, int> p and out Func<int, int> p: the callee would assign to a closure type it cannot name
    public void Analyze(ParameterSyntax node, ref ValidationContext context)
    {
        if (node.Type is { } signatureType &&
            context.SemanticModel.GetTypeSymbol(signatureType) is { TypeKind: TypeKind.Delegate } parameterType)
        {
            ReportClassInSignature(parameterType, signatureType, ref context);
        }

        // Span<Func<int, int>> p: the elements have no one closure type, as in a local of that type
        if (node.Type is { } spanType && IsSpanOfDelegates(context.SemanticModel.GetTypeSymbol(spanType)))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, spanType, GpuCodeConstraints.ArrayOfDelegates);
        }

        if (node.Type is { } type &&
            node.Modifiers.AsStackEnumerable().Any(static m => m.IsKind(SyntaxKind.RefKeyword) || m.IsKind(SyntaxKind.OutKeyword)) &&
            context.SemanticModel.GetTypeSymbol(type) is { TypeKind: TypeKind.Delegate })
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, type, GpuCodeConstraints.ReferenceToDelegate);
        }
    }

    // Func<int, int> g = f.Invoke: C# creates a delegate from f, which throws where f is null (ArgumentException); the
    // device copies the delegate, so a delegate that may be null is not accepted
    public void Analyze(MemberAccessExpressionSyntax node, ref ValidationContext context)
    {
        if (DelegateInvocation.IsInvokeMethodGroup(node, context.SemanticModel.GetSymbol(node)) &&
            !DelegateNullCheck.IsProvenNonNull(node.Expression, context.SemanticModel))
        {
            context.ReportDiagnostic(
                GSharpDiagnostics.UnsupportedSyntax,
                node,
                GpuCodeConstraints.InvokeGroupOfNullableDelegate);
        }
    }

    // Func<int, int>[] anywhere (a parameter, a cast, new Func<int, int>[2]): the closures of the elements have different
    // types. A declaration is reported at its own type; the array that initializes it is not reported again
    public void Analyze(ArrayTypeSyntax node, ref ValidationContext context)
    {
        if (context.SemanticModel.GetTypeSymbol(node) is IArrayTypeSymbol { ElementType.TypeKind: TypeKind.Delegate } &&
            node.Parent is not VariableDeclarationSyntax &&
            !IsInitializerOfDeclaration(node.Parent))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.ArrayOfDelegates);
        }
    }

    // new[] { Square, Negate }
    public void Analyze(ImplicitArrayCreationExpressionSyntax node, ref ValidationContext context)
    {
        if (context.SemanticModel.GetTypeSymbol(node) is IArrayTypeSymbol { ElementType.TypeKind: TypeKind.Delegate } &&
            !IsInitializerOfDeclaration(node))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.ArrayOfDelegates);
        }
    }

    // [Square, Negate] converted to an array or a span of delegates
    public void Analyze(CollectionExpressionSyntax node, ref ValidationContext context)
    {
        var converted = context.SemanticModel.GetConvertedTypeSymbol(node);
        var element = converted switch
        {
            IArrayTypeSymbol array => array.ElementType,
            INamedTypeSymbol { TypeArguments: [var single] } => single,
            _ => null
        };
        if (element is { TypeKind: TypeKind.Delegate } && !IsInitializerOfDeclaration(node))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.ArrayOfDelegates);
        }
    }

    // k switch { 0 => Square, _ => x => x }: the arms merge into one delegate, as ?: does
    public void Analyze(SwitchExpressionSyntax node, ref ValidationContext context)
    {
        var model = context.SemanticModel;
        if (model.GetConvertedTypeSymbol(node) is not { TypeKind: TypeKind.Delegate })
        {
            return;
        }

        foreach (var arm in node.Arms)
        {
            if (!IsStaticMethodValue(arm.Expression, model))
            {
                context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.ReassignedDelegate);
                return;
            }
        }
    }

    // null where a delegate whose result is a delegate is expected: the null delegate is typed by its result
    public void Analyze(LiteralExpressionSyntax node, ref ValidationContext context)
    {
        // f == null and f is null test the delegate: the literal is not written
        if (node.IsKind(SyntaxKind.NullLiteralExpression) &&
            node.Parent is not (BinaryExpressionSyntax or ConstantPatternSyntax) &&
            context.SemanticModel.GetConvertedTypeSymbol(node) is INamedTypeSymbol
            {
                TypeKind: TypeKind.Delegate,
                DelegateInvokeMethod.ReturnType.TypeKind: TypeKind.Delegate
            })
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.NullDelegateOfDelegateResult);
        }
    }

    public void Analyze(SimpleLambdaExpressionSyntax node, ref ValidationContext context) =>
        AnalyzeLambdaResult(node, node.Block, node.ExpressionBody, ref context);

    public void Analyze(ParenthesizedLambdaExpressionSyntax node, ref ValidationContext context) =>
        AnalyzeLambdaResult(node, node.Block, node.ExpressionBody, ref context);

    public void Analyze(AnonymousMethodExpressionSyntax node, ref ValidationContext context) =>
        AnalyzeLambdaResult(node, node.Block, node.ExpressionBody, ref context);

    // x => y => x + y: the inner closure keeps x by reference, and x is gone when the outer call has returned. The inner
    // closure is also returned through a cast ((Func<int, int>)(y => x + y)) and through a local of the outer lambda that
    // holds it (Func<int, int> inner = y => x + y; return inner;)
    private static void AnalyzeLambdaResult(
        AnonymousFunctionExpressionSyntax node,
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        ref ValidationContext context)
    {
        if (context.SemanticModel.GetConvertedTypeSymbol(node) is not INamedTypeSymbol
            {
                TypeKind: TypeKind.Delegate,
                DelegateInvokeMethod.ReturnType.TypeKind: TypeKind.Delegate
            })
        {
            return;
        }

        var model = context.SemanticModel;
        if (expressionBody is not null && ReturnsClosure(expressionBody, node, model))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.LambdaReturningLambda);
            return;
        }

        if (block is null)
        {
            return;
        }

        foreach (var child in block.DescendantNodes(
                     static n => n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax))
        {
            if (child is ReturnStatementSyntax { Expression: { } value } && ReturnsClosure(value, node, model))
            {
                context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.LambdaReturningLambda);
                return;
            }
        }
    }

    // Whether the value returned by <lambda> is a closure made inside it: a lambda, or a local (or a local function) that
    // <lambda> declares and that holds one, also through a cast or the Invoke method group of the closure (f.Invoke is
    // f). A static method is a function pointer, which nothing dangles from; a copy of a closure made outside <lambda>
    // keeps only what outlives the call
    private static bool ReturnsClosure(ExpressionSyntax value, AnonymousFunctionExpressionSyntax lambda, SemanticModel model)
    {
        var returned = UnwrapDelegateValue(value, model);
        if (returned is AnonymousFunctionExpressionSyntax)
        {
            return true;
        }

        if (returned is not IdentifierNameSyntax)
        {
            return false;
        }

        return model.GetSymbol(returned) switch
        {
            ILocalSymbol local => IsDeclaredIn(local, lambda) && HoldsClosureOf(local, lambda, model),
            IMethodSymbol { MethodKind: MethodKind.LocalFunction } function => IsDeclaredIn(function, lambda),
            _ => false
        };
    }

    // Whether <local>, declared in <lambda>, holds a closure made inside it: its initializer is not a static method, and
    // not a copy of another variable that holds none (var copy = existing, where existing is declared outside <lambda>)
    private static bool HoldsClosureOf(ILocalSymbol local, AnonymousFunctionExpressionSyntax lambda, SemanticModel model) =>
        GetInitializer(local) switch
        {
            null => true,
            var initializer when IsStaticMethodValue(initializer, model) => false,
            var initializer when UnwrapDelegateValue(initializer, model) is IdentifierNameSyntax =>
                ReturnsClosure(initializer, lambda, model),
            _ => true
        };

    // The delegate that <value> is: without parentheses, casts and the Invoke method group (f.Invoke is the delegate f)
    private static ExpressionSyntax UnwrapDelegateValue(ExpressionSyntax value, SemanticModel model)
    {
        var current = value.UnwrapParentheses();
        while (true)
        {
            switch (current)
            {
                case CastExpressionSyntax cast:
                    current = cast.Expression.UnwrapParentheses();
                    break;
                case MemberAccessExpressionSyntax access
                    when DelegateInvocation.IsInvokeMethodGroup(access, model.GetSymbol(access)):
                    current = access.Expression.UnwrapParentheses();
                    break;
                default:
                    return current;
            }
        }
    }

    private static bool IsDeclaredIn(ISymbol symbol, SyntaxNode scope) =>
        symbol.DeclaringSyntaxReferences is [var reference] &&
        reference.SyntaxTree == scope.SyntaxTree &&
        scope.Span.Contains(reference.Span);

    // The value of 'Func<int, int>[] table = <this>': the declaration is reported at its type
    private static bool IsInitializerOfDeclaration(SyntaxNode? node) =>
        node is not null &&
        (node.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax } } ||
         node.Parent is ArrayCreationExpressionSyntax creation && IsInitializerOfDeclaration(creation));

    // Span<Func<int, int>> and ReadOnlySpan<Func<int, int>>: a span of delegates has the same element type problem as an array
    private static bool IsSpanOfDelegates(ITypeSymbol? type) =>
        type is INamedTypeSymbol
        {
            Name: "Span" or "ReadOnlySpan",
            ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
            TypeArguments: [{ TypeKind: TypeKind.Delegate }]
        };

    // A class other than string and object (which have rules of their own), an interface, or an array of those; an array
    // of a value type is a device type
    private static bool IsClass(ITypeSymbol type) =>
        type switch
        {
            IArrayTypeSymbol array => IsClass(array.ElementType),
            { TypeKind: TypeKind.Interface } => true,
            { TypeKind: TypeKind.Class, SpecialType: not (SpecialType.System_String or SpecialType.System_Object) } => true,
            _ => false
        };

    // A delegate type names its classes in its signature (the Invoke method): a delegate type declared by the user, or the type
    // of 'var f = (Derived d) => 1'. A type written with type arguments (Func<Derived, int>) has those reported at the
    // arguments, so only what the declaration of the delegate itself names is looked at there (delegate int D<T>(Ref r, T x)).
    // Reported at the type of the declaration
    private static void ReportClassInSignature(ITypeSymbol delegateType, TypeSyntax syntax, ref ValidationContext context)
    {
        if (delegateType is not INamedTypeSymbol { DelegateInvokeMethod: { } constructed } named)
        {
            return;
        }

        var invoke = constructed;
        if (syntax is GenericNameSyntax or QualifiedNameSyntax { Right: GenericNameSyntax })
        {
            if (named.OriginalDefinition.DelegateInvokeMethod is not { } definition)
            {
                return;
            }

            invoke = definition;
        }

        var hasClass = IsClass(invoke.ReturnType);
        foreach (var parameter in invoke.Parameters)
        {
            hasClass |= IsClass(parameter.Type);
        }

        if (hasClass)
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, syntax, GpuCodeConstraints.ClassInDelegateType);
        }
    }

    // A local without an initial value, and a ref or out parameter, are reported at their declaration
    private static bool IsReportedAtDeclaration(ExpressionSyntax target, SemanticModel model) =>
        target.UnwrapParentheses() is IdentifierNameSyntax identifier &&
        model.GetSymbol(identifier) switch
        {
            ILocalSymbol local => GetInitializer(local) is null,
            IParameterSymbol parameter => parameter.RefKind is RefKind.Ref or RefKind.Out,
            _ => false
        };

    private static bool HoldsOnlyStaticMethods(ExpressionSyntax target, SemanticModel model) =>
        target.UnwrapParentheses() is IdentifierNameSyntax identifier &&
        model.GetSymbol(identifier) is ILocalSymbol local &&
        GetInitializer(local) is { } initializer &&
        IsStaticMethodValue(initializer, model);

    private static ExpressionSyntax? GetInitializer(ILocalSymbol local) =>
        local.DeclaringSyntaxReferences is [var reference] &&
        reference.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } value }
            ? value
            : null;

    // A static method group, or a conditional or switch expression whose every branch is one (c ? Sq : Neg): each is the
    // function pointer of one type, so the value is a function pointer as well
    private static bool IsStaticMethodValue(ExpressionSyntax expression, SemanticModel model)
    {
        switch (expression.UnwrapParentheses())
        {
            case ConditionalExpressionSyntax conditional:
                return IsStaticMethodValue(conditional.WhenTrue, model) && IsStaticMethodValue(conditional.WhenFalse, model);
            case SwitchExpressionSyntax switchExpression:
                foreach (var arm in switchExpression.Arms)
                {
                    if (!IsStaticMethodValue(arm.Expression, model))
                    {
                        return false;
                    }
                }

                return true;
            case var other:
                return IsStaticMethodGroup(other, model);
        }
    }

    // Sq, (Func<int,int>)Sq and new Func<int,int>(Sq) of a static method: a function pointer. A local function and an
    // extension method called on its receiver (a reduced form, which has a closure) are closures; an extension method named
    // through its class (Ext.M) is a static method
    private static bool IsStaticMethodGroup(ExpressionSyntax expression, SemanticModel model)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return IsStaticMethodGroup(parenthesized.Expression, model);
            case CastExpressionSyntax cast:
                return IsStaticMethodGroup(cast.Expression, model);
            case BaseObjectCreationExpressionSyntax { ArgumentList.Arguments: [var argument] }:
                return IsStaticMethodGroup(argument.Expression, model);
            case IdentifierNameSyntax or MemberAccessExpressionSyntax:
                return model.GetSymbol(expression) is IMethodSymbol
                {
                    MethodKind: MethodKind.Ordinary,
                    IsStatic: true,
                    ReducedFrom: null
                };
            default:
                return false;
        }
    }
}
