namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports a call in GPU code, or a method group it names, whose target is a method of another assembly that the
/// project's dialect does not implement (GSH0109), and a call of an intrinsic that the project's dialect declares it
/// does not implement (GSH0054, a warning: the transpiler writes a runtime failure), from the decision the transpiler
/// writes the call by (<see cref="CallTargetClassifier"/>). The calls that C# makes without a call in the source are
/// decided the same way: the builder of a collection expression (<see cref="CollectionBuilderMethod"/>), the
/// <c>Add</c> of each element of a collection expression of a struct and of a collection initializer
/// (<see cref="ImplicitAddCalls"/>) and the <c>GetPinnableReference</c> of a <c>fixed</c> statement
/// (<see cref="PinnableReferenceLookup"/>).
/// </summary>
/// <remarks>
/// [WHY] The analyzer runs the transpiler for the CUDA dialect only (<see cref="TranspilerFailureCheck"/>), whose
/// mapping is not the one of a project that targets another dialect; this rule asks the classifier with the dialect of
/// the project (<see cref="ValidationContext.Dialect"/>), and <see cref="TranspilerFailureCheck"/> drops the GSH0109 of
/// its CUDA run. A method of the project without a device definition (GSH0107) does not depend on the dialect and is
/// reported through <see cref="TranspilerFailureCheck"/>.
/// </remarks>
internal sealed class CallTargetRule :
    ISyntaxValidationRule<InvocationExpressionSyntax>,
    ISyntaxValidationRule<MemberAccessExpressionSyntax>,
    ISyntaxValidationRule<IdentifierNameSyntax>,
    ISyntaxValidationRule<CollectionExpressionSyntax>,
    ISyntaxValidationRule<BaseObjectCreationExpressionSyntax>,
    ISyntaxValidationRule<VariableDeclaratorSyntax>
{
    public static readonly CallTargetRule Instance = new();

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            GSharpDiagnostics.UnmappedMethodCalledFromGpuCode,
            GSharpDiagnostics.IntrinsicNotImplementedByDialect,
            GSharpDiagnostics.UnsupportedSyntax
        );

    private CallTargetRule()
    {
    }

    public void Analyze(InvocationExpressionSyntax node, ref ValidationContext context)
    {
        if (context.SemanticModel.GetSymbol(node) is IMethodSymbol called)
        {
            Report(node, called, ref context, reportsUnsupportedIntrinsic: true);
        }
    }

    // A method group named with its type or receiver (U.F)
    public void Analyze(MemberAccessExpressionSyntax node, ref ValidationContext context)
    {
        if (context.SemanticModel.GetSymbol(node) is IMethodSymbol called &&
            MethodGroupReference.Is(node, context.SemanticModel))
        {
            Report(node, called, ref context, reportsUnsupportedIntrinsic: false, isMethodGroup: true);
        }
    }

    // A method group named alone (F, also through using static); the name of a member access is analyzed there
    public void Analyze(IdentifierNameSyntax node, ref ValidationContext context)
    {
        if (node.Parent is MemberAccessExpressionSyntax access && access.Name == node)
        {
            return;
        }

        if (context.SemanticModel.GetSymbol(node) is IMethodSymbol called &&
            MethodGroupReference.Is(node, context.SemanticModel))
        {
            Report(node, called, ref context, reportsUnsupportedIntrinsic: false, isMethodGroup: true);
        }
    }

    // Coll c = [a, b] calls the [CollectionBuilder] method of Coll
    public void Analyze(CollectionExpressionSyntax node, ref ValidationContext context)
    {
        // A class that has [CollectionBuilder] is not built on a device (GSH0001, reported where it is written)
        if (CollectionExpressionTargets.Classify(node, context.SemanticModel) is
                { Kind: CollectionExpressionTargetKind.Builder, Type: { } type } &&
            CollectionBuilderMethod.Find(type) is { } builder)
        {
            Report(node, builder, ref context, reportsUnsupportedIntrinsic: true);
        }

        // Coll c = [a, b] of a struct with Add calls Add for each element
        ReportImplicitAdds(node, ref context);
    }

    // new Coll { a, b } and Member = { a } inside it call Add for each element
    public void Analyze(BaseObjectCreationExpressionSyntax node, ref ValidationContext context)
    {
        if (node.Initializer is null)
        {
            return;
        }

        foreach (var descendant in node.Initializer.DescendantNodesAndSelf())
        {
            // A creation inside an element is analyzed as the creation that it is
            if (descendant is InitializerExpressionSyntax initializer &&
                initializer.IsKind(SyntaxKind.CollectionInitializerExpression) &&
                initializer.FirstAncestorOrSelf<BaseObjectCreationExpressionSyntax>() == node)
            {
                ReportImplicitAdds(initializer, ref context);
            }
        }
    }

    private void ReportImplicitAdds(SyntaxNode node, ref ValidationContext context)
    {
        foreach (var call in ImplicitAddCalls.Of(node, context.SemanticModel))
        {
            Report(call.Site, call.Add, ref context, reportsUnsupportedIntrinsic: true);
        }
    }

    // fixed (int* p = s) calls s.GetPinnableReference()
    public void Analyze(VariableDeclaratorSyntax node, ref ValidationContext context)
    {
        if (node.Parent?.Parent is FixedStatementSyntax &&
            node.Initializer?.Value is { } value &&
            PinnableReferenceLookup.Find(value, context.SemanticModel) is { } method)
        {
            Report(value, method, ref context, reportsUnsupportedIntrinsic: true);
        }
    }

    // [WHY] Only the plans that depend on the dialect; a call in the arguments of a call that C# removes is never
    // emitted. Only a call of an intrinsic the dialect does not implement becomes a runtime failure.
    // An instance device function method group cannot form a delegate without boxing a receiver copy (GSH0003).
    private static void Report(SyntaxNode node, IMethodSymbol called, ref ValidationContext context,
        bool reportsUnsupportedIntrinsic, bool isMethodGroup = false)
    {
        if (isMethodGroup &&
            !RemovedCalls.IsInRemovedCall(node, context.SemanticModel) &&
            CallTargetClassifier.IsUnsupportedInstanceMethodGroup(called, context.Dialect))
        {
            context.ReportDiagnostic(
                GSharpDiagnostics.UnsupportedSyntax,
                node,
                CallTargetClassifier.InstanceDeviceFunctionMethodGroup);
            return;
        }

        var plan = CallTargetClassifier.Classify(called, node, context.SemanticModel, context.Dialect);
        var reported = plan.Kind == CallTargetKind.Unmapped ||
                       (reportsUnsupportedIntrinsic && plan.Kind == CallTargetKind.UnsupportedIntrinsic);
        if (!reported || RemovedCalls.IsInRemovedCall(node, context.SemanticModel))
        {
            return;
        }

        context.ReportDiagnostic(plan.Descriptor, node, plan.MessageArgs);
    }
}
