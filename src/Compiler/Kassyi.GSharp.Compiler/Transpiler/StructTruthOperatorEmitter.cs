namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Emits the <c>operator true</c> and <c>operator false</c> of a struct as value-returning device functions
/// (<c>__gsharp_fn_...__op_True</c> / <c>__op_False</c>), which a <c>&amp;&amp;</c> or <c>||</c> over an operator macro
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
    /// Records that a condition of the method calls <paramref name="truthOperator"/>, whose definition the method then
    /// writes (<see cref="WriteTestedDefinitions"/>) unless the struct definition holds it
    /// (<see cref="IsEmittedTruthOperator"/>).
    /// </summary>
    public static void Use(IMethodSymbol truthOperator, ref TranspileContext context)
    {
        StructOrdering.RegisterUsedStructIfApplicable(truthOperator.ContainingType, ref context);
        if (IsEmittedTruthOperator(truthOperator, context.Query.SemanticModel.Compilation))
        {
            return;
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

            var guard = "__GSHARP_OPFN_" + GlobalCppNames.GetFunctionName(method) + "__";
            context.Emitter.Writer.AppendLine("#ifndef " + guard).AppendLine("#define " + guard);

            // [WHY] The body can name the struct's own members and is checked as one of the struct (GSH0062)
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
