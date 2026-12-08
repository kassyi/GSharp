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
/// A class in a delegate type (<c>Func&lt;Derived, int&gt;</c>), an array of delegates (<c>Func&lt;int, int&gt;[]</c>),
/// a delegate that is reassigned, merged by <c>?:</c> or <c>??</c> from anything but static methods, a delegate local
/// without an initial value, and a <c>ref</c> or <c>out</c> delegate parameter are reported. Static methods are one type
/// (the function pointer), so a variable that holds one and is assigned another is accepted.
/// </para>
/// </remarks>
internal sealed class DelegateRepresentationRule :
    ISyntaxValidationRule<GenericNameSyntax>,
    ISyntaxValidationRule<VariableDeclarationSyntax>,
    ISyntaxValidationRule<AssignmentExpressionSyntax>,
    ISyntaxValidationRule<ConditionalExpressionSyntax>,
    ISyntaxValidationRule<BinaryExpressionSyntax>,
    ISyntaxValidationRule<ParameterSyntax>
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

    // Func<int, int>[] table, and a delegate local that has no initial value (the device type of the variable is the type
    // of its initializer)
    public void Analyze(VariableDeclarationSyntax node, ref ValidationContext context)
    {
        var type = context.SemanticModel.GetTypeSymbol(node.Type);
        if (type is IArrayTypeSymbol { ElementType.TypeKind: TypeKind.Delegate })
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node.Type, GpuCodeConstraints.ArrayOfDelegates);
            return;
        }

        if (type is not { TypeKind: TypeKind.Delegate } || node.Parent is not LocalDeclarationStatementSyntax)
        {
            return;
        }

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

        if (HoldsOnlyStaticMethods(node.Left, model) && IsStaticMethodGroup(node.Right, model))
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
            (IsStaticMethodGroup(node.WhenTrue, model) && IsStaticMethodGroup(node.WhenFalse, model)))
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
        if (node.Type is { } type &&
            node.Modifiers.AsStackEnumerable().Any(static m => m.IsKind(SyntaxKind.RefKeyword) || m.IsKind(SyntaxKind.OutKeyword)) &&
            context.SemanticModel.GetTypeSymbol(type) is { TypeKind: TypeKind.Delegate })
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, type, GpuCodeConstraints.ReferenceToDelegate);
        }
    }

    // A class other than string and object (which have rules of their own); an array of a value type is a device type
    private static bool IsClass(ITypeSymbol type) =>
        type is { TypeKind: TypeKind.Class, SpecialType: not (SpecialType.System_String or SpecialType.System_Object) };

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
        IsStaticMethodGroup(initializer, model);

    private static ExpressionSyntax? GetInitializer(ILocalSymbol local) =>
        local.DeclaringSyntaxReferences is [var reference] &&
        reference.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } value }
            ? value
            : null;

    // Sq, (Func<int,int>)Sq and new Func<int,int>(Sq) of a static method: a function pointer. A local function and an
    // extension method called on its receiver are closures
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
                    ReducedFrom: null,
                    IsExtensionMethod: false
                };
            default:
                return false;
        }
    }
}
