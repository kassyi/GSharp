using Kassyi.Curius.Compiler.Analysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The type-key scopes that a device function needs and does not enter when a struct member that managed execution does
/// not copy calls it: the call runs the function as the user wrote it, and only the copy opens the scopes
/// (<see cref="ManagedTypeKeyedMembers"/>).
/// </summary>
internal static class TypeKeyedUnscopedCalls
{
    // A generic function that calls itself with a larger type argument at every turn nests them without end: the walk
    // does not follow a function whose type arguments nest deeper than this or name more types than MaxParts
    private const int MaxNesting = 16;
    private const int MaxParts = 1024;

    // Ends a walk that branches at every turn: the generic functions met after this many are left out. The others are
    // finite
    private const int MaxConstructedFunctions = 4096;

    /// <summary>
    /// The closed struct whose member <paramref name="function"/>, or a device function that it calls, uses outside the
    /// scope of that struct when it runs as written; <see langword="null"/> when there is none. A use of
    /// <paramref name="openScope"/>, the struct whose scope is open at the call, is inside it.
    /// </summary>
    public static INamedTypeSymbol? FindStruct(IMethodSymbol function, INamedTypeSymbol? openScope,
        Compilation compilation) =>
        FindStruct(function, openScope, compilation, new VisitedFunctions());

    private static INamedTypeSymbol? FindStruct(IMethodSymbol called, INamedTypeSymbol? openScope,
        Compilation compilation, VisitedFunctions visited)
    {
        var function = called.GetConstructedReducedFrom() ?? called;
        // [WHY] Roslyn gives a partial method of a constructed type (G<short>) no PartialImplementationPart, so the
        // definition is asked for the part that has the body
        var withBody = function.OriginalDefinition.PartialImplementationPart ?? function;
        if (!visited.TryAdd(function) ||
            !DeviceFunctionBodies.TryGet(withBody, compilation, out var bodies))
        {
            return null;
        }

        var typeArguments = TypeArgumentMap.Of(function);
        foreach (var body in bodies)
        {
            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            foreach (var node in body.DescendantNodesAndSelf())
            {
                if (node is ExpressionSyntax expression &&
                    FindStruct(expression, model, typeArguments, openScope, visited) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static bool IsConstructed(IMethodSymbol function) =>
        !SymbolEqualityComparer.Default.Equals(function, function.OriginalDefinition);

    private static bool NestsTooDeep(IMethodSymbol function)
    {
        var parts = MaxParts;
        foreach (var argument in function.TypeArguments)
        {
            if (NestsTooDeep(argument, MaxNesting, ref parts))
            {
                return true;
            }
        }

        return function.ContainingType is { } type && NestsTooDeep(type, MaxNesting + 1, ref parts);
    }

    private static bool NestsTooDeep(ITypeSymbol type, int nesting, ref int parts)
    {
        if (nesting < 0 || --parts < 0)
        {
            return true;
        }

        switch (type)
        {
            case IArrayTypeSymbol array:
                return NestsTooDeep(array.ElementType, nesting - 1, ref parts);
            case IPointerTypeSymbol pointer:
                return NestsTooDeep(pointer.PointedAtType, nesting - 1, ref parts);
        }

        for (var named = type as INamedTypeSymbol; named is not null; named = named.ContainingType)
        {
            foreach (var argument in named.TypeArguments)
            {
                if (NestsTooDeep(argument, nesting - 1, ref parts))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // A struct member that the function uses is not followed: its own uses are reported where they are written
    private static INamedTypeSymbol? FindStruct(ExpressionSyntax expression, SemanticModel model,
        TypeArgumentMap typeArguments, INamedTypeSymbol? openScope, VisitedFunctions visited)
    {
        if (ManagedTypeKeyedMembers.FindScopeStruct(expression, model) is { } used &&
            typeArguments.Substitute(used) is INamedTypeSymbol closedStruct &&
            !SymbolEqualityComparer.Default.Equals(closedStruct, openScope))
        {
            return closedStruct;
        }

        // A conversion or a truth test that the expression runs enters the scope of its struct too
        var operators = ImmutableArray.CreateBuilder<TypeKeyedOperator>();
        ManagedTypeKeyedMembers.FindOperatorScopes(expression, model, operators);
        foreach (var scope in operators)
        {
            if (typeArguments.Substitute(scope.Struct) is INamedTypeSymbol closedOperand &&
                !SymbolEqualityComparer.Default.Equals(closedOperand, openScope))
            {
                return closedOperand;
            }
        }

        return expression is SimpleNameSyntax name && model.GetSymbol(name) is IMethodSymbol called &&
               FindCallee(name, called, model, typeArguments) is { } callee &&
               callee.HasDeviceFunctionAttribute() && !NameofOperator.Encloses(name, model)
            ? FindStruct(callee, openScope, model.Compilation, visited)
            : null;
    }

    // The function that runs: for a member of an interface called through a type parameter (R.Read()), the
    // implementation of the type argument
    private static IMethodSymbol? FindCallee(SimpleNameSyntax name, IMethodSymbol called, SemanticModel model,
        TypeArgumentMap typeArguments) =>
        called.ContainingType is { TypeKind: TypeKind.Interface } &&
        name.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } access &&
        access.Name == name &&
        model.GetOperation(call) is IInvocationOperation invocation &&
        DirectCallees.GetConstrainedReceiver(invocation) is { } receiver
            ? DirectCallees.FindImplementation(
                typeArguments.Substitute(called),
                typeArguments.Substitute(receiver),
                model.Compilation)
            : typeArguments.Substitute(called);

    // The functions that a walk has met, within the limits that end it
    private sealed class VisitedFunctions
    {
        private readonly HashSet<IMethodSymbol> _functions = new(SymbolEqualityComparer.Default);
        private int _constructedCount;

        // False for a function met before and for a generic one past the limits
        public bool TryAdd(IMethodSymbol function) =>
            _functions.Add(function) &&
            (!IsConstructed(function) ||
             (++_constructedCount <= MaxConstructedFunctions && !NestsTooDeep(function)));
    }
}
