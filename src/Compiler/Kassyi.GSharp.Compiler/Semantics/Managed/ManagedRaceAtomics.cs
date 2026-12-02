namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Which calls are atomic operations that the managed path reports to the race entry, with their family and the way the
/// call passes its operands (<see cref="ManagedRaceAccess"/>): the <c>Gpu.Atomic*</c> and <c>Gpu.ReductionAdd</c>
/// intrinsics of Kassyi.GSharp.Core and the <see cref="System.Threading.Interlocked"/> methods that a kernel may call.
/// </summary>
/// <remarks>
/// [WHY] A call is recognized by its symbol, as in <see cref="SyncIntrinsicClassifier"/>: a user's own type named
/// <c>Gpu</c> or <c>Interlocked</c> is not one, and any spelling of the call reaches the same method. A generic
/// overload (<c>Interlocked.Exchange&lt;T&gt;</c> of a reference type) and a location that is not a 32-bit or 64-bit
/// number are not reported: a kernel holds no object to exchange.
/// </remarks>
internal static class ManagedRaceAtomics
{
    /// <summary>
    /// The plan of the atomic call <paramref name="node"/>; <see langword="null"/> when it is not an atomic operation
    /// that the managed path reports.
    /// </summary>
    public static RaceAtomicPlan? Plan(InvocationExpressionSyntax node, SemanticModel model) =>
        model.GetSymbol(node) is IMethodSymbol method ? Plan(method, IsResultUsed(node, method)) : null;

    /// <summary>
    /// The plan of a call of <paramref name="method"/> whose result is used when <paramref name="usesResult"/> is set;
    /// <see langword="null"/> when the method is not an atomic operation that the managed path reports.
    /// </summary>
    public static RaceAtomicPlan? Plan(IMethodSymbol method, bool usesResult)
    {
        if (method is not
            {
                IsGenericMethod: false,
                IsStatic: true,
                ContainingType: { ContainingType: null } type,
                Parameters: [{ RefKind: RefKind.Ref or RefKind.RefReadOnlyParameter, Type: { } location }, ..] parameters
            } ||
            !IsReportedNumber(location))
        {
            return null;
        }

        var family = type switch
        {
            { Name: TypeConstants.GpuType } when type.ContainingNamespace.IsCoreNamespace() =>
                GetGpuFamily(method.Name, location),
            { Name: TypeConstants.InterlockedType } when type.ContainingNamespace.IsSystemThreading() =>
                GetInterlockedFamily(method.Name),
            _ => null
        };
        if (family is not { } found)
        {
            return null;
        }

        var operands = parameters.Length - 1;
        var shape = operands switch
        {
            0 => RaceAtomicShape.NoOperand,
            1 => RaceAtomicShape.Value,
            2 when found == RaceAtomicFamily.CompareExchange => RaceAtomicShape.Compare,
            _ => (RaceAtomicShape?)null
        };
        if (shape is not { } known || !HasSameTypes(parameters, location))
        {
            return null;
        }

        return new RaceAtomicPlan(
            found,
            known,
            location,
            FixedOperand: found == RaceAtomicFamily.Load ? 0UL : 1UL,
            FirstIsExpected: type.Name == TypeConstants.GpuType,
            UsesResult: usesResult && !method.ReturnsVoid);
    }

    // Whether the call is an expression statement, or assigns to a discard: nothing reads what it returns
    private static bool IsResultUsed(InvocationExpressionSyntax node, IMethodSymbol method)
    {
        var parent = node.Parent;
        return !method.ReturnsVoid &&
               parent switch
               {
                   ExpressionStatementSyntax => false,
                   // void M() => Interlocked.Add(...): the value is dropped, as for a statement
                   ArrowExpressionClauseSyntax
                   {
                       Parent: MethodDeclarationSyntax { ReturnType: PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword } }
                   } => false,
                   AssignmentExpressionSyntax
                   {
                       Left: IdentifierNameSyntax { Identifier.ValueText: "_" }
                   } assignment => assignment.Right != node,
                   _ => true
               };
    }

    // The intrinsics take every operand in the type of the location, which is what the report writes the operand as
    private static bool HasSameTypes(ImmutableArray<IParameterSymbol> parameters, ITypeSymbol location)
    {
        for (var i = 1; i < parameters.Length; i++)
        {
            if (!SymbolEqualityComparer.Default.Equals(parameters[i].Type, location) ||
                parameters[i].RefKind != RefKind.None)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsReportedNumber(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64
            or SpecialType.System_UInt64 or SpecialType.System_Single or SpecialType.System_Double;

    private static bool IsFloatingPoint(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_Single or SpecialType.System_Double;

    private static RaceAtomicFamily? GetGpuFamily(string name, ITypeSymbol location) => name switch
    {
        "AtomicAdd" or "ReductionAdd" => IsFloatingPoint(location) ? RaceAtomicFamily.FloatAdd : RaceAtomicFamily.Add,
        "AtomicSub" => RaceAtomicFamily.Add,
        "AtomicExch" => RaceAtomicFamily.Exchange,
        "AtomicMin" => IsFloatingPoint(location) ? RaceAtomicFamily.FloatMinMax : RaceAtomicFamily.Min,
        "AtomicMax" => IsFloatingPoint(location) ? RaceAtomicFamily.FloatMinMax : RaceAtomicFamily.Max,
        "AtomicInc" => RaceAtomicFamily.IncrementWrap,
        "AtomicDec" => RaceAtomicFamily.DecrementWrap,
        "AtomicCAS" => RaceAtomicFamily.CompareExchange,
        "AtomicAnd" => RaceAtomicFamily.And,
        "AtomicOr" => RaceAtomicFamily.Or,
        "AtomicXor" => RaceAtomicFamily.Xor,
        _ => null
    };

    private static RaceAtomicFamily? GetInterlockedFamily(string name) => name switch
    {
        "Add" or "Increment" or "Decrement" => RaceAtomicFamily.Add,
        "Exchange" => RaceAtomicFamily.Exchange,
        "CompareExchange" => RaceAtomicFamily.CompareExchange,
        "And" => RaceAtomicFamily.And,
        "Or" => RaceAtomicFamily.Or,
        "Read" => RaceAtomicFamily.Load,
        _ => null
    };
}
