namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports each string expression that device code uses as a string value and cannot make (GSH0002): the argument of a
/// string parameter of a device function, an operand of <c>==</c> or <c>!=</c> that compares two strings, and the string
/// that <c>Length</c>, an element or <c>foreach</c> reads, and the string that <c>fixed (char* p = text)</c> pins (the
/// pointer is that of the view). The device makes a constant, <c>null</c>, a string parameter,
/// and a <c>?:</c> or <c>??</c> of those (<see cref="DeviceStringValue"/>); <c>"n" + x</c>, <c>x.ToString()</c> and
/// <c>$"{x}"</c> have no value on it, and the report is at the expression, so no C++ pointer arithmetic is written for
/// them.
/// </summary>
internal sealed class DeviceStringRule :
    ISyntaxValidationRule<ArgumentSyntax>,
    ISyntaxValidationRule<BinaryExpressionSyntax>,
    ISyntaxValidationRule<MemberAccessExpressionSyntax>,
    ISyntaxValidationRule<ElementAccessExpressionSyntax>,
    ISyntaxValidationRule<ForEachStatementSyntax>,
    ISyntaxValidationRule<VariableDeclaratorSyntax>,
    ISyntaxValidationRule<InvocationExpressionSyntax>,
    ISyntaxValidationRule<IsPatternExpressionSyntax>
{
    public static readonly DeviceStringRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(GSharpDiagnostics.StringNotSupported);

    private DeviceStringRule()
    {
    }

    public void Analyze(ArgumentSyntax node, ref ValidationContext context)
    {
        if (DeviceStringEmitter.IsDeviceFunctionStringArgument(node, context.SemanticModel))
        {
            ReportUnsupported(node.Expression, ref context);
        }
    }

    public void Analyze(BinaryExpressionSyntax node, ref ValidationContext context)
    {
        var model = context.SemanticModel;
        if ((node.IsKind(SyntaxKind.EqualsExpression) || node.IsKind(SyntaxKind.NotEqualsExpression)) &&
            !model.GetSafeConstantValue(node).HasValue &&
            GpuCodeConstraints.IsString(model.GetConvertedTypeSymbol(node.Left)) &&
            GpuCodeConstraints.IsString(model.GetConvertedTypeSymbol(node.Right)))
        {
            ReportUnsupported(node.Left, ref context);
            ReportUnsupported(node.Right, ref context);
        }
    }

    public void Analyze(MemberAccessExpressionSyntax node, ref ValidationContext context)
    {
        if (context.SemanticModel.GetSymbol(node) is IPropertySymbol
            {
                Name: nameof(string.Length),
                ContainingType.SpecialType: SpecialType.System_String
            })
        {
            ReportUnsupported(node.Expression, ref context);
        }
    }

    public void Analyze(ElementAccessExpressionSyntax node, ref ValidationContext context)
    {
        if (node.ArgumentList.Arguments.Count == 1 &&
            GpuCodeConstraints.IsString(context.SemanticModel.GetTypeSymbol(node.Expression)))
        {
            ReportUnsupported(node.Expression, ref context);
        }
    }

    // string.IsNullOrEmpty(<value>)
    public void Analyze(InvocationExpressionSyntax node, ref ValidationContext context)
    {
        if (node.ArgumentList.Arguments is [var argument] &&
            context.SemanticModel.GetSymbol(node) is IMethodSymbol method &&
            InvocationRuleClaims.ClaimsStringIsNullOrEmpty(method))
        {
            ReportUnsupported(argument.Expression, ref context);
        }
    }

    // <value> is null, <value> is not null
    public void Analyze(IsPatternExpressionSyntax node, ref ValidationContext context)
    {
        if (DeviceStringEmitter.IsNullPattern(node) &&
            GpuCodeConstraints.IsString(context.SemanticModel.GetTypeSymbol(node.Expression)))
        {
            ReportUnsupported(node.Expression, ref context);
        }
    }

    public void Analyze(ForEachStatementSyntax node, ref ValidationContext context)
    {
        if (GpuCodeConstraints.IsString(context.SemanticModel.GetTypeSymbol(node.Expression)))
        {
            ReportUnsupported(node.Expression, ref context);
        }
    }

    // fixed (char* p = <value>)
    public void Analyze(VariableDeclaratorSyntax node, ref ValidationContext context)
    {
        if (node.Parent?.Parent is FixedStatementSyntax &&
            node.Initializer?.Value is { } value &&
            GpuCodeConstraints.IsString(context.SemanticModel.GetTypeSymbol(value)))
        {
            ReportUnsupported(value, ref context);
        }
    }

    private static void ReportUnsupported(ExpressionSyntax expression, ref ValidationContext context)
    {
        // A string local is reported where it is declared (UnsupportedConstructRule), not at each use
        if (!DeviceStringValue.IsSupported(expression, context.SemanticModel) &&
            context.SemanticModel.GetSymbol(expression) is not ILocalSymbol)
        {
            context.ReportDiagnostic(GSharpDiagnostics.StringNotSupported, expression);
        }
    }
}
