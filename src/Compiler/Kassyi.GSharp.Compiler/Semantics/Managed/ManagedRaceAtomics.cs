using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Which calls are atomic operations that the managed path reports to the race entry, with their family and the way the
/// call passes its operands (<see cref="ManagedRaceAccess"/>): the <c>Gpu.Atomic*</c> and <c>Gpu.ReductionAdd</c>
/// intrinsics of Kassyi.GSharp.Core and the <see cref="System.Threading.Interlocked"/> methods that a kernel may call.
/// </summary>
/// <remarks>
/// [WHY] A call is recognized by its symbol, as in <see cref="SyncIntrinsicClassifier"/>: a user's own type named
/// <c>Gpu</c> or <c>Interlocked</c> is not one, and any spelling of the call reaches the same method. A generic
/// overload (<c>Interlocked.Exchange&lt;T&gt;</c>, <c>CompareExchange&lt;T&gt;</c>) and the overloads for objects are not
/// reported: a kernel holds no object to exchange. <c>Volatile.Read</c> and <c>Volatile.Write</c> are reported as a
/// plain read and write of their location (<see cref="PlanVolatile(IMethodSymbol)"/>).
/// </remarks>
internal static class ManagedRaceAtomics
{
    /// <summary>
    /// The plan of the atomic call <paramref name="node"/>; <see langword="null"/> when it is not an atomic operation
    /// that the managed path reports.
    /// </summary>
    public static RaceAtomicPlan? Plan(InvocationExpressionSyntax node, SemanticModel model) =>
        model.GetSymbol(node) is IMethodSymbol method ? Plan(method, IsResultUsed(node, method, model)) : null;

    /// <summary>
    /// The plan of the call <paramref name="node"/> of <c>Volatile.Read</c> or <c>Volatile.Write</c>;
    /// <see langword="null"/> for any other call.
    /// </summary>
    public static RaceVolatilePlan? PlanVolatile(InvocationExpressionSyntax node, SemanticModel model) =>
        model.GetSymbol(node) is IMethodSymbol method && GetLocationArgument(node, method) is not null
            ? PlanVolatile(method)
            : null;

    /// <summary>
    /// The position, among the arguments as they are written, of the argument that binds to the first parameter of
    /// <paramref name="method"/> (the location), found by the name of a named argument and by position otherwise;
    /// <see langword="null"/> when none does or it is not passed with <c>ref</c> or <c>in</c>.
    /// </summary>
    /// <param name="node">The call.</param>
    /// <param name="method">The method it calls.</param>
    /// <returns>The position, or null.</returns>
    public static int? GetLocationArgument(InvocationExpressionSyntax node, IMethodSymbol method)
    {
        var arguments = node.ArgumentList.Arguments;
        for (var i = 0; i < arguments.Count; i++)
        {
            var index = arguments[i].NameColon is { } name ? IndexOfParameter(method, name.Name.Identifier.ValueText) : i;
            if (index == 0)
            {
                return arguments[i].RefKindKeyword.Kind() is SyntaxKind.RefKeyword or SyntaxKind.InKeyword ? i : null;
            }
        }

        return null;
    }

    /// <summary>The position of the parameter called <paramref name="name"/> of <paramref name="method"/>, or -1.</summary>
    /// <param name="method">The method.</param>
    /// <param name="name">The name of the parameter.</param>
    /// <returns>The position, or -1.</returns>
    public static int IndexOfParameter(IMethodSymbol method, string name)
    {
        for (var i = 0; i < method.Parameters.Length; i++)
        {
            if (method.Parameters[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// The plan of a call of <paramref name="method"/> when it is <c>Volatile.Read</c> or <c>Volatile.Write</c> of a
    /// location; <see langword="null"/> otherwise.
    /// </summary>
    public static RaceVolatilePlan? PlanVolatile(IMethodSymbol method) =>
        method is
        {
            IsStatic: true,
            Name: "Read" or "Write",
            ContainingType: { Name: "Volatile", ContainingType: null } type,
            Parameters: [{ RefKind: RefKind.Ref or RefKind.RefReadOnlyParameter, Type: { } location }, ..]
        } &&
        type.ContainingNamespace.IsSystemThreading() &&
        location is not (IPointerTypeSymbol or { IsRefLikeType: true })
            ? new RaceVolatilePlan(method.Name == "Write", location)
            : null;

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
            UsesResult: usesResult && !method.ReturnsVoid,
            NegateOperand: method.Name is "AtomicSub" or "Decrement");
    }

    // Whether anything reads what the call returns: no for an expression statement (also the body of a void lambda,
    // local function or method, and the initializer or incrementor of a for), and for a discard, parenthesized or not.
    // Read from the operation of the user's source, where the context is known; a node that does not map back is
    // judged by its syntax
    private static bool IsResultUsed(InvocationExpressionSyntax node, IMethodSymbol method, SemanticModel model)
    {
        if (method.ReturnsVoid)
        {
            return false;
        }

        return model.GetSafeOperation(node) is { } operation ? !IsValueIgnored(operation) : IsResultUsed(node);
    }

    // The value of an expression that a statement ignores, or that an assignment to a discard takes and that is ignored
    // itself: _ = Interlocked.Increment(ref x); but not return _ = Interlocked.Increment(ref x);
    private static bool IsValueIgnored(IOperation operation)
    {
        var parent = operation.Parent;
        while (parent is IParenthesizedOperation)
        {
            operation = parent;
            parent = parent.Parent;
        }

        return parent switch
        {
            IExpressionStatementOperation => true,
            ISimpleAssignmentOperation { Target: IDiscardOperation } assignment when assignment.Value == operation =>
                IsValueIgnored(assignment),
            _ => false
        };
    }

    // The syntax of a node without an operation: a statement, or the value of an assignment to a discard that a statement
    // ignores
    private static bool IsResultUsed(SyntaxNode node)
    {
        var current = node;
        while (current.Parent is ParenthesizedExpressionSyntax parenthesized)
        {
            current = parenthesized;
        }

        return current.Parent switch
        {
            ExpressionStatementSyntax => false,
            AssignmentExpressionSyntax
            {
                Left: IdentifierNameSyntax { Identifier.ValueText: "_" }
            } assignment when assignment.Right == current => IsResultUsed(assignment),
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
            or SpecialType.System_UInt64 or SpecialType.System_Single or SpecialType.System_Double
            or SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16
            or SpecialType.System_UInt16 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr;

    private static bool IsFloatingPoint(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_Single or SpecialType.System_Double;

    private static RaceAtomicFamily? GetGpuFamily(string name, ITypeSymbol location) => name switch
    {
        "AtomicAdd" or "ReductionAdd" => IsFloatingPoint(location) ? RaceAtomicFamily.FloatAdd : RaceAtomicFamily.Add,
        "AtomicSub" => RaceAtomicFamily.Add,
        "AtomicExch" => RaceAtomicFamily.Exchange,
        "AtomicMin" => GetMinMaxFamily(location, RaceAtomicFamily.Min, RaceAtomicFamily.MinUnsigned),
        "AtomicMax" => GetMinMaxFamily(location, RaceAtomicFamily.Max, RaceAtomicFamily.MaxUnsigned),
        "AtomicInc" => RaceAtomicFamily.IncrementWrap,
        "AtomicDec" => RaceAtomicFamily.DecrementWrap,
        "AtomicCAS" => RaceAtomicFamily.CompareExchange,
        "AtomicAnd" => RaceAtomicFamily.And,
        "AtomicOr" => RaceAtomicFamily.Or,
        "AtomicXor" => RaceAtomicFamily.Xor,
        _ => null
    };

    // A minimum or maximum orders the bits of the location as its type does: a floating-point one is its own family, an
    // unsigned integer one is not the signed one of the same bits
    private static RaceAtomicFamily GetMinMaxFamily(ITypeSymbol location, RaceAtomicFamily signed,
        RaceAtomicFamily unsigned) =>
        IsFloatingPoint(location) ? RaceAtomicFamily.FloatMinMax : IsUnsigned(location) ? unsigned : signed;

    private static bool IsUnsigned(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_UInt32 or SpecialType.System_UInt64 or SpecialType.System_Byte
            or SpecialType.System_UInt16 or SpecialType.System_UIntPtr;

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
