using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Emits the <c>operator true</c> and <c>operator false</c> of a struct as value-returning device functions
/// (<c>__curius_fn_...__op_True</c> / <c>__op_False</c>), which a <c>&amp;&amp;</c> or <c>||</c> over an operator macro
/// of the struct calls to test its left operand (<see cref="OperatorMacroCallPlanner.PlanConditional"/>).
/// </summary>
/// <remarks>
/// [WHY] Only the operators that such a <c>&amp;&amp;</c> or <c>||</c> can call are emitted: <c>operator false</c>
/// when the struct maps <c>&amp;</c> to an operator macro, <c>operator true</c> when it maps <c>|</c>. Nothing else
/// calls them on the device, and a struct's definition is written wherever the struct is used, so emitting every truth
/// operator would transpile bodies that no kernel runs. A <c>ref struct</c> is no exception: unlike its conversions,
/// which stay inline C++ members for buffer forwarding, its truth operators are plain value-returning functions.
/// </remarks>
internal static class StructTruthOperatorEmitter
{
    private static readonly ConditionalWeakTable<Compilation, StrongBox<bool>> s_hasTruthOperatorsCache = new();

    // [WHY] The walk of the bodies is the same for every construction of an operator and every condition that tests
    // one, so it is made once per definition
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_reachesExpansiveCycle = new();

    /// <summary>
    /// Whether <paramref name="compilation"/> declares or imports any user-defined <c>operator true</c> or
    /// <c>operator false</c>. <see cref="Rules.ExpressionInterceptors.TruthOperatorInterceptor"/> uses it to skip the
    /// per-expression semantic model queries in a compilation without one.
    /// </summary>
    public static bool HasTruthOperators(Compilation compilation) =>
        s_hasTruthOperatorsCache.GetValue(compilation, static comp => new StrongBox<bool>(
            comp.ContainsSymbolsWithName(WellKnownMemberNames.TrueOperatorName, SymbolFilter.Member) ||
            comp.ContainsSymbolsWithName(WellKnownMemberNames.FalseOperatorName, SymbolFilter.Member) ||
            ImportedStructMembers.HasImportedTruthOperators(comp))).Value;

    /// <summary>
    /// The user-defined <c>operator true</c> that C# calls to test <paramref name="operation"/> as a condition of an
    /// <c>if</c>, <c>while</c>, <c>do</c>, <c>for</c> or <c>?:</c> (the implicit True operation over the same syntax),
    /// looking through the implicit conversions of the same expression (a struct converted to the nullable parameter
    /// of a lifted operator); <see langword="null"/> when there is none.
    /// </summary>
    /// <remarks>
    /// [WHY] Roslyn does not give that call a syntax node of its own, so the native path
    /// (<see cref="Rules.ExpressionInterceptors.TruthOperatorInterceptor"/>) and the managed type-key scope
    /// (<see cref="ManagedTypeKeyedMembers.FindOperatorScopes"/>) find it here and cannot disagree.
    /// </remarks>
    public static IMethodSymbol? FindImplicitTest(IOperation? operation)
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
        } && IsTruthOperator(truthOperator)
            ? truthOperator
            : null;
    }

    /// <summary>
    /// Whether <paramref name="method"/> is a user-defined <c>operator true</c> or <c>operator false</c>.
    /// </summary>
    public static bool IsTruthOperator(IMethodSymbol? method) =>
        method is
        {
            MethodKind: MethodKind.UserDefinedOperator,
            Name: WellKnownMemberNames.TrueOperatorName or WellKnownMemberNames.FalseOperatorName
        };

    /// <summary>
    /// Whether <paramref name="method"/> is an <c>operator true</c> or <c>operator false</c> emitted as a device
    /// function: one of a struct emitted for the device (a <c>ref struct</c> included) that maps the matching
    /// <c>|</c> or <c>&amp;</c> to an operator macro, with a body, or recorded by the assembly that declares it
    /// (<see cref="DeviceExportTable"/>).
    /// </summary>
    public static bool IsEmittedTruthOperator(IMethodSymbol? method, Compilation compilation) =>
        IsTruthOperator(method) &&
        method is { ContainingType: { } containingType } &&
        EmittedUserTypes.IsEmittedUserType(containingType) &&
        MapsConditionalOperator(containingType, method.Name) &&
        (TryGetDeclaration(method, out _) ||
         (DeviceExportTable.IsOutside(method, compilation) && DeviceExportTable.TryFind(method, out _)));

    /// <summary>
    /// Writes the truth operators of <paramref name="structSym"/> that <see cref="IsEmittedTruthOperator"/> emits.
    /// </summary>
    public static void WriteTruthOperators(INamedTypeSymbol structSym, ref TranspileContext context,
        StructBodyPlacement placement = StructBodyPlacement.Inline)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        foreach (var member in structSym.GetMembers())
        {
            if (member is IMethodSymbol method &&
                IsEmittedTruthOperator(method, compilation) &&
                TryGetDeclaration(method, out var declaration) &&
                compilation.ContainsSyntaxTree(declaration.SyntaxTree))
            {
                StructConversionEmitter.WriteOperatorFunction(method, declaration, ref context, placement);
            }
        }
    }

    /// <summary>
    /// <paramref name="truthOperator"/> as a member of its struct with the type arguments of <paramref name="context"/>
    /// in place of the type parameters of the definition of <paramref name="context"/>: the operator that a condition in
    /// a body of a generic struct names is the member of the open struct (<c>Flag&lt;T&gt;</c>, <c>H&lt;T&gt;</c>), while the
    /// body is emitted for one construction (<c>Flag&lt;int&gt;</c>). <paramref name="truthOperator"/> itself when there is
    /// nothing to replace.
    /// </summary>
    public static IMethodSymbol Resolve(IMethodSymbol truthOperator, INamedTypeSymbol? context, Compilation compilation)
    {
        if (StructTypeSubstitution.SubstituteTypeParameters(truthOperator.ContainingType, context, compilation) is not
                INamedTypeSymbol containing ||
            containing.IsEqualTo(truthOperator.ContainingType))
        {
            return truthOperator;
        }

        foreach (var member in containing.GetMembers(truthOperator.Name))
        {
            if (member is IMethodSymbol candidate && candidate.OriginalDefinition.IsEqualTo(truthOperator.OriginalDefinition))
            {
                return candidate;
            }
        }

        return truthOperator;
    }

    /// <summary>
    /// The operator among <paramref name="tested"/> whose struct <paramref name="truthOperator"/>'s struct is a larger
    /// construction of (<c>G&lt;Wrap&lt;int&gt;&gt;</c> of <c>G&lt;int&gt;</c>), when <paramref name="truthOperator"/>
    /// tests through an expansive cycle of type parameters; or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// [WHY] An operator body that tests a larger construction at every turn of a cycle of type parameters
    /// (<c>G&lt;T&gt;</c> testing <c>G&lt;Wrap&lt;T&gt;&gt;</c>, directly, through another struct or through a helper it
    /// calls) would add one more construction for ever; the walk stops there, and the condition reports CURI0126. Two
    /// constructions that a body tests with constant type arguments (<c>G&lt;int&gt;</c> and
    /// <c>G&lt;Wrap&lt;int&gt;&gt;</c>) are both emitted, as <see cref="GenericExpansion"/> decides for structs
    /// (StructOrdering.IsUnboundedExpansion). Only the bodies that the tested operator reaches count: an
    /// <c>operator false</c> that no condition tests, and that is not emitted, makes no finite <c>operator true</c> fail.
    /// </remarks>
    public static IMethodSymbol? FindGrownFrom(IMethodSymbol truthOperator, IEnumerable<IMethodSymbol> tested,
        Compilation compilation)
    {
        foreach (var earlier in tested)
        {
            if (string.Equals(earlier.Name, truthOperator.Name, StringComparison.Ordinal) &&
                GrowingGenericStructs.GrowsOutOf(truthOperator.ContainingType, earlier.ContainingType) &&
                ReachesExpansiveCycle(truthOperator, compilation))
            {
                return earlier;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a body that the definition of <paramref name="owner"/> writes makes, itself or through a truth operator
    /// it tests or a function it calls, a larger construction at every turn of a cycle of type parameters.
    /// </summary>
    public static bool ReachesExpansiveCycleFromBodies(INamedTypeSymbol owner, Compilation compilation)
    {
        foreach (var method in GenericExpansion.GetMethods(owner, compilation))
        {
            if (StructBodyDependencies.IsEmittedBody(method, compilation) && ReachesExpansiveCycle(method, compilation))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the bodies that calling the method writes make a larger construction at every turn of a cycle. An
    // operator true or false that the struct definition does not hold is written only where a condition tests it
    private static bool ReachesExpansiveCycle(IMethodSymbol method, Compilation compilation) =>
        s_reachesExpansiveCycle.For(compilation).GetOrAdd(GenericExpansion.GetCanonicalDefinition(method),
            d => ReachedExpansion.ReachesExpansiveCycle(d, compilation,
                member => !IsTruthOperator(member) || IsEmittedTruthOperator(member, compilation)));

    /// <summary>
    /// Records that a condition of the method calls <paramref name="truthOperator"/>, whose definition the method then
    /// writes (<see cref="WriteTestedDefinitions"/>) unless the struct definition holds it
    /// (<see cref="IsEmittedTruthOperator"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] The definition is written after the struct definitions, so the structs its body names (and the bodies of the
    /// truth operators it tests in turn) are registered here, before the struct definitions are ordered and written: the
    /// body is transpiled only when the definition is written, too late to add a struct.
    /// </remarks>
    public static void Use(IMethodSymbol truthOperator, ref TranspileContext context)
    {
        StructOrdering.RegisterUsedStructIfApplicable(truthOperator.ContainingType, ref context);
        var compilation = context.Query.SemanticModel.Compilation;
        if (IsEmittedTruthOperator(truthOperator, compilation))
        {
            return;
        }

        foreach (var (bodyType, _) in StructBodyDependencies.GetTestedTruthOperatorTypes(truthOperator, compilation))
        {
            StructOrdering.RegisterUsedStructIfApplicable(bodyType, ref context);
        }

        context.Emitter.TruthOperatorUses++;
        var isRecorded = context.Emitter.TestedTruthOperators
            .AsStackEnumerable()
            .Any(truthOperator, static (recorded, op) => recorded.IsEqualTo(op));
        if (!isRecorded)
        {
            context.Emitter.TestedTruthOperators.Add(truthOperator);
        }
    }

    /// <summary>
    /// Writes <c>struct &lt;name&gt;;</c> and the prototype of each truth operator of <paramref name="structSym"/> that has
    /// a body here, in front of the struct, inside its include guard.
    /// </summary>
    /// <remarks>
    /// [WHY] A function in the global namespace must be declared before a member body of the struct, of a struct defined
    /// after it, or of a Dispose or comparison member calls it; the definition comes at the end of the method's text
    /// (<see cref="WriteTestedDefinitions"/>) or after the struct (<see cref="WriteTruthOperators"/>).
    /// </remarks>
    public static void WriteTruthOperatorDeclarations(INamedTypeSymbol structSym, ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        var wroteForwardDeclaration = false;
        foreach (var member in structSym.GetMembers())
        {
            if (member is not IMethodSymbol method || !IsTruthOperator(method) ||
                !TryGetDeclaration(method, out var declaration) || !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
            {
                continue;
            }

            if (!wroteForwardDeclaration)
            {
                context.Emitter.Writer.Append("struct ").AppendFullyQualifiedCppName(structSym).AppendLine(";");
                wroteForwardDeclaration = true;
            }

            StructConversionEmitter.WriteOperatorFunction(method, declaration, ref context, StructBodyPlacement.Declaration);
        }
    }

    /// <summary>
    /// Writes the definition of each truth operator that a condition of the method calls
    /// (<see cref="Emitter.TestedTruthOperators"/>), each under an include guard of its own. Call it after the method
    /// body and before the struct definitions are written: the body can use more structs and test more operators.
    /// </summary>
    public static void WriteTestedDefinitions(ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        for (var i = 0; i < context.Emitter.TestedTruthOperators.Count; i++)
        {
            var method = context.Emitter.TestedTruthOperators[i];
            if (!TryGetDeclaration(method, out var declaration) || !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
            {
                continue;
            }

            var guard = "__CURIUS_OPFN_" + GlobalCppNames.GetFunctionName(method) + "__";
            context.Emitter.Writer.AppendLine("#ifndef " + guard).AppendLine("#define " + guard);

            // [WHY] The body can name the struct's own members and is checked as one of the struct (CURI0062)
            var previousStructType = context.Emitter.CurrentStructType;
            context.Emitter.CurrentStructType = method.ContainingType;
            try
            {
                StructConversionEmitter.WriteOperatorFunction(method, declaration, ref context);
            }
            finally
            {
                context.Emitter.CurrentStructType = previousStructType;
            }

            context.Emitter.Writer.AppendLine("#endif").AppendLine();
        }
    }

    // Whether <type> maps the operator that && (for operator false) or || (for operator true) calls to an operator
    // macro
    private static bool MapsConditionalOperator(INamedTypeSymbol type, string truthOperatorName) =>
        type.GetMembers(truthOperatorName == WellKnownMemberNames.FalseOperatorName
                ? WellKnownMemberNames.BitwiseAndOperatorName
                : WellKnownMemberNames.BitwiseOrOperatorName)
            .AsStackEnumerable()
            .Any(static member => member.HasAttribute(KnownAttributes.GpuOperatorMacro));

    private static bool TryGetDeclaration(IMethodSymbol method,
        [NotNullWhen(true)] out OperatorDeclarationSyntax? declaration) =>
        method.TryGetDeclaringSyntax(out declaration) &&
        (declaration.Body != null || declaration.ExpressionBody != null);
}
