namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports the constructs that the transpiler cannot emit: <c>new</c> of a class (GSH0001), <see cref="string"/>
/// (GSH0002), and function pointer variables, stack arrays of a dynamic size, unsupported switch expression arms,
/// operator macros without a target, <c>checked</c> / <c>unchecked</c> and calls of a <c>[GpuKernel]</c> method
/// (GSH0003).
/// </summary>
/// <remarks>
/// The transpiler decides with the same <see cref="GpuCodeConstraints"/> members and emits nothing for these.
/// <c>checked</c> and <c>unchecked</c> (#723) are reported here rather than from the transpiler's failures: inside a
/// constant (<c>unchecked((int)3e10) * 1</c>) the transpiler writes the value and never visits them, and C# leaves that
/// value unspecified. Where the transpiler does visit them it still fails (the generator's <c>#error</c>), and
/// <c>TranspilerFailureCheck</c> drops that failure so that the analyzer reports each one once.
/// </remarks>
internal sealed class UnsupportedConstructRule :
    ISyntaxValidationRule<VariableDeclarationSyntax>,
    ISyntaxValidationRule<PredefinedTypeSyntax>,
    ISyntaxValidationRule<BaseObjectCreationExpressionSyntax>,
    ISyntaxValidationRule<SwitchExpressionArmSyntax>,
    ISyntaxValidationRule<AssignmentExpressionSyntax>,
    ISyntaxValidationRule<CheckedExpressionSyntax>,
    ISyntaxValidationRule<CheckedStatementSyntax>,
    ISyntaxValidationRule<InvocationExpressionSyntax>,
    ISyntaxValidationRule<MemberAccessExpressionSyntax>,
    ISyntaxValidationRule<IdentifierNameSyntax>,
    ISyntaxValidationRule<BinaryExpressionSyntax>
{
    public static readonly UnsupportedConstructRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
        GSharpDiagnostics.ObjectCreationNotSupported,
        GSharpDiagnostics.StringNotSupported,
        GSharpDiagnostics.UnsupportedSyntax);

    private UnsupportedConstructRule()
    {
    }

    public void Analyze(VariableDeclarationSyntax node, ref ValidationContext context)
    {
        var type = context.SemanticModel.GetTypeSymbol(node.Type);
        if (GpuCodeConstraints.IsString(type))
        {
            context.ReportDiagnostic(GSharpDiagnostics.StringNotSupported, node.Type);
        }

        if (GpuCodeConstraints.IsFunctionPointer(type))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node.Type, node.Type.Kind().ToString());
        }

        // The transpiler declares a stack array only for a local declaration or a fixed statement
        if (node.Parent is not (LocalDeclarationStatementSyntax or FixedStatementSyntax))
        {
            return;
        }

        foreach (var variable in node.Variables)
        {
            if (GpuCodeConstraints.FindDynamicArraySize(variable, type, context.SemanticModel) is { } size)
            {
                context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, size, GpuCodeConstraints.DynamicArraySize);
            }
        }
    }

    // A declaration's type is checked with the declaration, which also catches 'var'; the signature is not device code
    public void Analyze(PredefinedTypeSyntax node, ref ValidationContext context)
    {
        if (!node.Keyword.IsKind(SyntaxKind.StringKeyword) ||
            (node.Parent is VariableDeclarationSyntax declaration && declaration.Type == node) ||
            IsInSignature(node) ||
            IsReceiverOfIsNullOrEmpty(node, context.SemanticModel))
        {
            return;
        }

        context.ReportDiagnostic(GSharpDiagnostics.StringNotSupported, node);
    }

    // string.IsNullOrEmpty(s): the type name is the receiver of a call that the device writes for a device string
    private static bool IsReceiverOfIsNullOrEmpty(PredefinedTypeSyntax node, SemanticModel model) =>
        node.Parent is MemberAccessExpressionSyntax access && access.Expression == node &&
        model.GetSymbol(access) is IMethodSymbol method && InvocationRuleClaims.ClaimsStringIsNullOrEmpty(method);

    public void Analyze(CheckedExpressionSyntax node, ref ValidationContext context) =>
        context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, node.Kind().ToString());

    public void Analyze(CheckedStatementSyntax node, ref ValidationContext context) =>
        context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, node.Kind().ToString());

    // A kernel runs only through its launcher; in device code a call of it has no C++ form (#880). A call that C#
    // removes, or one in its arguments, never runs (#1728)
    public void Analyze(InvocationExpressionSyntax node, ref ValidationContext context)
    {
        if (context.SemanticModel.GetSymbol(node) is IMethodSymbol method &&
            method.OriginalDefinition.HasAttribute(KnownAttributes.GpuKernel) &&
            !RemovedCalls.IsInRemovedCall(node, context.SemanticModel))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node,
                GpuCodeConstraints.FormatKernelCalledFromDeviceCode(method));
        }
    }

    // A kernel named without a call (U.K, K) would be called through the delegate it converts to
    public void Analyze(MemberAccessExpressionSyntax node, ref ValidationContext context) =>
        ReportKernelMethodGroup(node, ref context);

    public void Analyze(IdentifierNameSyntax node, ref ValidationContext context)
    {
        // The name of a member access is analyzed with the access
        if (node.Parent is not MemberAccessExpressionSyntax access || access.Name != node)
        {
            ReportKernelMethodGroup(node, ref context);
        }
    }

    private static void ReportKernelMethodGroup(SyntaxNode node, ref ValidationContext context)
    {
        if (context.SemanticModel.GetSymbol(node) is IMethodSymbol method &&
            method.OriginalDefinition.HasAttribute(KnownAttributes.GpuKernel) &&
            MethodGroupReference.Is(node, context.SemanticModel) &&
            !RemovedCalls.IsInRemovedCall(node, context.SemanticModel))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node,
                GpuCodeConstraints.FormatKernelNamedInDeviceCode(method));
        }
    }

    // a + b and a - b on delegates build a multicast delegate
    public void Analyze(BinaryExpressionSyntax node, ref ValidationContext context)
    {
        if (GpuCodeConstraints.IsDelegateCombination(node, context.SemanticModel))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.DelegateCombination);
        }
    }

    public void Analyze(BaseObjectCreationExpressionSyntax node, ref ValidationContext context)
    {
        var created = context.SemanticModel.GetTypeSymbol(node);
        // The exception of a throw is not an object of the device: the throw keeps its type and place (ThrowTranspiler)
        if (node.Parent is ThrowStatementSyntax or ThrowExpressionSyntax &&
            ThrowTranspiler.IsExceptionType(created, context.SemanticModel.Compilation))
        {
            return;
        }

        if (!GpuCodeConstraints.IsSupportedObjectCreation(created))
        {
            context.ReportDiagnostic(GSharpDiagnostics.ObjectCreationNotSupported, node,
                GpuCodeConstraints.ObjectCreation);
        }
    }

    public void Analyze(SwitchExpressionArmSyntax node, ref ValidationContext context)
    {
        if (node.WhenClause != null)
        {
            context.ReportDiagnostic(
                GSharpDiagnostics.UnsupportedSyntax,
                node.WhenClause,
                GpuCodeConstraints.SwitchArmWhenClauseNotSupported);
        }
        else if (!GpuCodeConstraints.IsSupportedSwitchArmPattern(node.Pattern))
        {
            context.ReportDiagnostic(
                GSharpDiagnostics.UnsupportedSyntax,
                node.Pattern,
                GpuCodeConstraints.SwitchArmPatternNotSupported);
        }
    }

    // An operator macro is expanded only as an assignment statement (MacroTranspiler)
    public void Analyze(AssignmentExpressionSyntax node, ref ValidationContext context)
    {
        if (GpuCodeConstraints.IsDelegateCombination(node, context.SemanticModel))
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.DelegateCombination);
            return;
        }

        if (node.Parent is not ExpressionStatementSyntax ||
            !OperatorMacroResolver.TryResolve(node, context.SemanticModel, out var macro))
        {
            return;
        }

        var failure = macro.Failure ??
                      OperatorMacroAssignment.GetUnassignedTargetFailure(node, macro, context.SemanticModel) ??
                      OperatorMacroAssignment.GetUnassignedContextFailure(node, macro, context.SemanticModel) ??
                      (context.NeedsManagedStateMachines && context.MethodSymbol.ContainingType is { } within
                          ? GetUnreachableTargetFailure(macro, within, context.SemanticModel.Compilation)
                          : null);
        if (failure is not null)
        {
            context.ReportDiagnostic(GSharpDiagnostics.UnsupportedSyntax, node, failure);
        }
    }

    // The first target of <macro> or of an operator macro nested in it that the managed expansion cannot call
    // (ManagedAccessorSet.GetUnreachableTargetFailure)
    private static string? GetUnreachableTargetFailure(OperatorMacroResolver.OperatorMacro macro,
        INamedTypeSymbol within, Compilation compilation)
    {
        if (macro.TargetMethod is { } target &&
            ManagedAccessorSet.GetUnreachableTargetFailure(target, within, compilation) is { } failure)
        {
            return failure;
        }

        if (macro.Nested.IsDefaultOrEmpty)
        {
            return null;
        }

        foreach (var nested in macro.Nested)
        {
            if (GetUnreachableTargetFailure(nested.Inner, within, compilation) is { } innerFailure)
            {
                return innerFailure;
            }
        }

        return null;
    }

    internal static bool IsInSignature(SyntaxNode node)
    {
        for (var current = node.Parent; current != null; current = current.Parent)
        {
            switch (current)
            {
                case ParameterSyntax or AttributeListSyntax or TypeParameterConstraintClauseSyntax:
                    return true;
                case LocalFunctionStatementSyntax localFunction when localFunction.ReturnType.FullSpan.Contains(node.Span):
                    return true;
                case MethodDeclarationSyntax method:
                    return method.ReturnType.FullSpan.Contains(node.Span);
            }
        }

        return false;
    }
}
