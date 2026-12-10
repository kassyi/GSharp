namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel;

/// <summary>
/// Runs the transpiler on a kernel or device function as <see cref="GpuKernelGenerator"/> does, for the CUDA dialect on
/// the user's own tree, and turns what it could not emit (<see cref="TranspileFailure"/>) into diagnostics.
/// </summary>
/// <remarks>
/// [WHY] The same approach as the LibraryImport analyzer of dotnet/runtime, which runs the stub generator and keeps only its
/// diagnostics: whether a construct can be emitted is decided once, by the code that emits it. A syntax kind that no rule
/// handles, including one that a newer C# adds, reaches <see cref="RoslynToCudaVisitor.DefaultVisit"/> and is reported as
/// GSH0003 without a list of rejected kinds; a check that depends on the context or the type is decided as the transpiler
/// decides it. The output is dropped.
/// <para>
/// Only the CUDA dialect runs: it transpiles the user's tree, so the plan is never lowered, which keeps the analyzer within
/// the generator's time. A failure that only the C++ dialect's lowered tree has is stated by the generator as
/// <c>#error</c> in the C++ output, and KernelDiagnosticsLeakTests checks that no such failure exists today. The records
/// of other assemblies are checked for the project's dialect (<see cref="Emitter.ChecksImportsForCuda"/>): a record that
/// failed for the other dialect only is no failure of the project.
/// </para>
/// </remarks>
internal static class TranspilerFailureCheck
{
    private static readonly ITranspilerDialect s_cudaDialect = new GSharpCudaDialect();

    // The failures that a rule of the analyzer reports itself in the method it walks, by ID and message arguments
    private static readonly (string Id, Func<object?[], bool> Matches)[] s_reportedByRules =
    [
        // UnsupportedConstructRule reports checked and unchecked, also where the transpiler writes a constant as its
        // value and never visits them; the generator still states them in the native source
        (
            GSharpDiagnostics.UnsupportedSyntax.Id,
            static args => args is
                [nameof(SyntaxKind.CheckedExpression) or nameof(SyntaxKind.UncheckedExpression) or
                nameof(SyntaxKind.CheckedStatement) or nameof(SyntaxKind.UncheckedStatement)]
        ),
        // CallTargetRule reports a call that the project's dialect does not implement, with the project's dialect;
        // this run's verdict is the CUDA dialect's
        (GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, static _ => true),
        // UserDefinedOperatorRule reports an operator without a device definition from the same decision, with the
        // project's dialect
        (GSharpDiagnostics.UserDefinedOperatorNotSupported.Id, static _ => true),
        // DeviceStringRule reports a string value that the device cannot make; the transpiler fails at the same
        // expression and marks the failure with an argument that the message does not use
        (
            GSharpDiagnostics.StringNotSupported.Id,
            static args => args is [DeviceStringEmitter.UnsupportedValueArgument]
        ),
        // KernelSignatureRule reports a device function parameter that holds a reference to a managed object
        (GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id, static _ => true),
        // ImportedDeviceCodeRule reports a conversion of an imported struct that has no usable record; the transpiler
        // fails at the same conversion with the same arguments. A conversion that an operator macro's argument takes
        // in C++ (ImportedStructMembers.ViaMacroArgument) is no C# conversion: no rule reports it
        (
            GSharpDiagnostics.DeviceFunctionNotExported.Id,
            static args => args is not [_, _, ImportedStructMembers.ViaMacroArgument]
        ),
        (
            GSharpDiagnostics.DeviceExportUnusable.Id,
            static args => args is not [_, _, _, ImportedStructMembers.ViaMacroArgument]
        ),
        // CallTargetRule reports instance device function method groups from CallTargetClassifier
        (
            GSharpDiagnostics.UnsupportedSyntax.Id,
            static args => args is [CallTargetClassifier.InstanceDeviceFunctionMethodGroup]
        ),
    ];

    /// <summary>Adds a diagnostic for each failure of the CUDA transpilation that the generator runs for <paramref name="method"/>.</summary>
    /// <remarks>
    /// When the transpiler throws, the failures of this method are dropped and nothing is added for it: the generator runs
    /// the same transpilation, catches the same exception and reports it as an internal error (GSH0048).
    /// </remarks>
    /// <param name="declaration">The declaration of the kernel or device function.</param>
    /// <param name="method">Its symbol.</param>
    /// <param name="semanticModel">The semantic model of the declaration.</param>
    /// <param name="isCuda">Whether the project's dialect is CUDA, for which the records of other assemblies are checked.</param>
    /// <param name="diagnostics">Receives the diagnostics.</param>
    public static void AddFailures(MethodDeclarationSyntax declaration, IMethodSymbol method, SemanticModel semanticModel,
        bool isCuda, ImmutableArray<Diagnostic>.Builder diagnostics)
    {
        var reportedBefore = diagnostics.Count;
        try
        {
            var isDeviceIteratorCandidate =
                method.HasAttribute(KnownAttributes.GpuDeviceFunction) &&
                !method.HasAttribute(KnownAttributes.GpuKernel) &&
                IteratorTypeResolver.ContainsDirectYield(declaration.Body);
            var isRecursiveIterator =
                isDeviceIteratorCandidate &&
                IteratorTypeResolver.IsRecursiveIterator(method, semanticModel.Compilation);
            Transpile(
                declaration,
                method,
                semanticModel,
                isCuda,
                new FailureSink(diagnostics, declaration, semanticModel.Compilation, isDeviceIteratorCandidate, isRecursiveIterator));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // [WHY] Not swallowed: GpuKernelGenerator reports this exception for the same method as GSH0048. Letting it
            // escape would fail the whole analyzer (AD0001) and lose the rules' diagnostics of every other method, and a
            // transpilation that stopped half way has no complete list of failures, so the partial one is withdrawn.
            diagnostics.Count = reportedBefore;
        }
    }

    private static void Transpile(MethodDeclarationSyntax declaration, IMethodSymbol method, SemanticModel semanticModel,
        bool isCuda, FailureSink sink)
    {
        if (method.HasAttribute(KnownAttributes.GpuKernel))
        {
            var plan = MethodEmissionPlan.Create(declaration, semanticModel, isKernel: true);
            MethodTranspiler.GenerateCudaSource(in plan, sink.Add, s_cudaDialect, out _, checksImportsForCuda: isCuda);
        }

        if (method.HasAttribute(KnownAttributes.GpuDeviceFunction))
        {
            var plan = MethodEmissionPlan.Create(declaration, semanticModel, isKernel: false);
            MethodTranspiler.GenerateCudaSignature(in plan, sink.Add, s_cudaDialect);
            MethodTranspiler.GenerateCudaSource(in plan, sink.Add, s_cudaDialect, out _, checksImportsForCuda: isCuda);
        }
    }

    private sealed class FailureSink(
        ImmutableArray<Diagnostic>.Builder diagnostics,
        MethodDeclarationSyntax declaration,
        Compilation compilation,
        bool isDeviceIteratorCandidate,
        bool isRecursiveIterator)
    {
        public void Add(TranspileFailure failure)
        {
            // [WHY] DeviceIteratorChecks already reports GSH0070 on the declaration of a recursive device iterator.
            // Transpiler failures for recursive iterators (whether expanding the recursive iterator body or a consumer
            // loop that invokes it) report a duplicate GSH0070 on that declaration; drop these forwarded failures so
            // the declaration diagnostic is reported exactly once.
            if (failure.Descriptor.Id == GSharpDiagnostics.IteratorShapeNotSupported.Id &&
                (isRecursiveIterator || failure.MessageArgs is [_, "recursive iterators are not supported"]))
            {
                return;
            }

            // A valid device iterator body is validated once by its own standalone expansion; drop failures located in
            // another standalone-validated iterator method so consumers do not re-report its body failures.
            // Inline depth expansion failures (GSH0070) are caused by the consumer's chain, not the target method body,
            // and have no other report, so they must not be dropped.
            if (failure.Descriptor.Id != GSharpDiagnostics.IteratorShapeNotSupported.Id &&
                IsInOtherDeviceIteratorMethod(failure.Location))
            {
                return;
            }

            if (failure.Descriptor.Id == GSharpDiagnostics.UnsupportedSyntax.Id &&
                failure.MessageArgs is
                    [nameof(SyntaxKind.YieldReturnStatement) or nameof(SyntaxKind.YieldBreakStatement)])
            {
                return;
            }

            // A rule reports these in the method it walks; one in code the rule does not walk (the getter of a
            // computed property) stays a failure here
            if (IsInDeclaration(failure.Location) &&
                s_reportedByRules
                    .AsStackEnumerable()
                    .Any(failure, static (rule, f) => rule.Id == f.Descriptor.Id && rule.Matches(f.MessageArgs)))
            {
                return;
            }

            if (isDeviceIteratorCandidate &&
                (failure.Descriptor.Id == GSharpDiagnostics.KernelReturnMustBeVoidOrBlittable.Id ||
                 failure.Descriptor.Id == GSharpDiagnostics.InstanceDeviceFunctionNotSupported.Id))
            {
                return;
            }

            diagnostics.Add(Diagnostic.Create(failure.Descriptor, failure.Location, failure.MessageArgs));
        }

        private bool IsInDeclaration(Location location) =>
            location.IsInSource && location.SourceTree == declaration.SyntaxTree &&
            declaration.Span.Contains(location.SourceSpan);

        private bool IsInOtherDeviceIteratorMethod(Location location)
        {
            if (!location.IsInSource)
            {
                return false;
            }

            if (location.SourceTree == declaration.SyntaxTree &&
                declaration.FullSpan.Contains(location.SourceSpan))
            {
                return false;
            }

            if (!compilation.ContainsSyntaxTree(location.SourceTree))
            {
                return false;
            }

            var node = location.SourceTree.GetRoot().FindNode(location.SourceSpan);
            if (node.FirstAncestorOrSelf<MethodDeclarationSyntax>() is not { } otherMethod ||
                otherMethod == declaration ||
                !otherMethod.HasBody())
            {
                return false;
            }

            var otherModel = compilation.GetSemanticModel(otherMethod.SyntaxTree);
            return otherModel.GetDeclaredSymbol(otherMethod) is IMethodSymbol otherSymbol &&
                   IteratorTypeResolver.IsDeviceIteratorMethod(otherSymbol) &&
                   !IteratorTypeResolver.IsRecursiveIterator(otherSymbol, compilation);
        }
    }
}
