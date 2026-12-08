using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.Locals;

/// <summary>
/// Decides whether a <c>SharedMemory&lt;T&gt;</c> local with a constant count is a pointer variable on CUDA rather than
/// the <c>__shared__</c> array itself (#2123).
/// </summary>
/// <remarks>
/// [WHY] A <c>SharedMemory&lt;T&gt;</c> is a <c>T*</c> on the device. The static declaration of a constant count is
/// the array <c>__shared__ T name[N]</c>, which decays to that pointer wherever the local is only read, and costs nothing:
/// its elements are known to be in shared memory. A C++ array is not assignable, and its address is a <c>T (*)[N]</c>
/// that no <c>T**</c> parameter takes, so a local that C# can assign or pass by reference becomes a pointer variable that
/// holds the array. Every use that is not known to read the value counts as such a use, so that a form the analysis does
/// not know falls on the side that always compiles.
/// </remarks>
internal static class SharedMemoryLocalUses
{
    /// <summary>
    /// Whether the local that <paramref name="declarator"/> declares can be assigned, or can have its address taken, by
    /// any use in its scope.
    /// </summary>
    public static bool NeedsPointerVariable(VariableDeclaratorSyntax declarator, SemanticModel semanticModel)
    {
        // The declaration of the source: a lowered body has no scope of its own to read the uses from
        if (!semanticModel.TryGetOriginalNode(declarator, out var node, out var model) ||
            node is not VariableDeclaratorSyntax original ||
            model.GetDeclaredSymbol(original) is not ILocalSymbol local)
        {
            return true;
        }

        // A local is in scope in the block that declares it, which is the whole switch for a section of it (a
        // for-initializer or a using resource is no case: a creation of this kind is a local declaration statement)
        var scope = original.FirstAncestorOrSelf<LocalDeclarationStatementSyntax>()?.Parent;
        if (scope is SwitchSectionSyntax)
        {
            scope = scope.Parent;
        }

        if (scope is null)
        {
            return true;
        }

        return scope.DescendantNodes()
            .AsStackEnumerable()
            .OfType<IdentifierNameSyntax>()
            .Any((model, local), static (identifier, state) => IsUseOtherThanReading(identifier, state.model, state.local));
    }

    private static bool IsUseOtherThanReading(IdentifierNameSyntax identifier, SemanticModel model, ILocalSymbol local) =>
        identifier.Identifier.ValueText == local.Name &&
        SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier).Symbol, local) &&
        (model.GetOperation(identifier) is not { } operation || !IsPlainRead(operation));

    // The uses that read the value of the local and keep no reference to the local itself: the instance of an element
    // access or a member, an argument passed by value, the value of an assignment or an initializer, a returned value
    private static bool IsPlainRead(IOperation use)
    {
        var parent = use.Parent;
        while (parent is IParenthesizedOperation or IConversionOperation)
        {
            use = parent;
            parent = parent.Parent;
        }

        return parent switch
        {
            // o[i], o.Length
            IPropertyReferenceOperation property => property.Instance == use,
            IFieldReferenceOperation field => field.Instance == use,
            IInvocationOperation invocation => invocation.Instance == use,
            // F(o): the parameter takes the value (an in parameter is passed by address, whatever the call writes)
            IArgumentOperation argument => argument.Parameter?.RefKind == RefKind.None,
            // x = o
            ISimpleAssignmentOperation assignment => assignment.Value == use && !assignment.IsRef,
            // var x = o, but not ref var x = ref o
            IVariableInitializerOperation initializer => initializer.Parent is IVariableDeclaratorOperation
            {
                Symbol.RefKind: RefKind.None
            },
            // return o, but not return ref o
            IReturnOperation => IsValueReturn(use),
            IConditionalOperation conditional => !conditional.IsRef && conditional.Condition != use,
            _ => false
        };
    }

    // The function that returns the local does not return it by reference
    private static bool IsValueReturn(IOperation use) =>
        use.SemanticModel?.GetEnclosingSymbol(use.Syntax.SpanStart) is IMethodSymbol
        {
            ReturnsByRef: false,
            ReturnsByRefReadonly: false
        };
}
