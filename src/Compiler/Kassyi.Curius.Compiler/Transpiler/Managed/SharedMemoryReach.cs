using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Whether the code of a property accessor or of a constructor may reach a <c>SharedMemory&lt;T&gt;</c> declaration, so
/// that managed execution has to run it in the type-key scope of its closed struct
/// (<see cref="ManagedTypeKeyedMembers"/>).
/// </summary>
/// <remarks>
/// The answer is no only for code made of the operations that <see cref="IsPlain"/> lists, none of which runs other
/// code: an operation that is not listed (a call, a creation, a use of another property with code) may reach one.
/// </remarks>
internal static class SharedMemoryReach
{
    private static readonly PerCompilationSymbolCache<ISymbol, bool> s_reach = new();

    /// <summary>
    /// Whether an accessor of <paramref name="property"/> may reach a declaration; not for an auto-property.
    /// </summary>
    public static bool MayReach(IPropertySymbol property, Compilation compilation) =>
        s_reach.For(compilation).GetOrAdd(property.OriginalDefinition,
            symbol => FindInDeclarations(symbol, compilation));

    /// <summary>
    /// Whether <paramref name="method"/> may reach a declaration: a constructor and the field initializer that it runs,
    /// or a conversion, an operator or a method, whose code is all that runs.
    /// </summary>
    public static bool MayReach(IMethodSymbol method, Compilation compilation) =>
        s_reach.For(compilation).GetOrAdd(method.OriginalDefinition, symbol =>
            FindInDeclarations(symbol, compilation) ||
            (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } &&
             FindInFieldInitializers(symbol.ContainingType, compilation)));

    // The symbol of a partial property or indexer is its defining declaration, which has no code: the implementing one
    // has it
    private static bool FindInDeclarations(ISymbol symbol, Compilation compilation) =>
        FindInDeclarationsOfPart(symbol, compilation) ||
        (GetImplementationPart(symbol) is { } implementation &&
         FindInDeclarationsOfPart(implementation, compilation));

    private static IPropertySymbol? GetImplementationPart(ISymbol symbol) =>
        (symbol as IPropertySymbol)?.PartialImplementationPart;

    private static bool FindInDeclarationsOfPart(ISymbol symbol, Compilation compilation)
    {
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            var syntax = reference.GetSyntax();
            var reaches = syntax switch
            {
                PropertyDeclarationSyntax { ExpressionBody: { } body } => RunsMoreThanPlainCode(body, compilation),
                IndexerDeclarationSyntax { ExpressionBody: { } body } => RunsMoreThanPlainCode(body, compilation),
                BasePropertyDeclarationSyntax { AccessorList: { } accessors } =>
                    AnyAccessorRunsMore(accessors, compilation),
                ConstructorDeclarationSyntax constructor => RunsMoreThanPlainCode(constructor, compilation),
                // A conversion, an operator or a method has its code in the declaration, or none (extern, abstract)
                ConversionOperatorDeclarationSyntax or OperatorDeclarationSyntax or MethodDeclarationSyntax =>
                    RunsMoreThanPlainCode(syntax, compilation),
                // A primary constructor only stores its parameters; a property of a record parameter is an
                // auto-property
                TypeDeclarationSyntax or ParameterSyntax => false,
                _ => true
            };
            if (reaches)
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnyAccessorRunsMore(AccessorListSyntax accessors, Compilation compilation)
    {
        foreach (var accessor in accessors.Accessors)
        {
            if ((accessor.Body is not null || accessor.ExpressionBody is not null) &&
                RunsMoreThanPlainCode(accessor, compilation))
            {
                return true;
            }
        }

        return false;
    }

    private static bool FindInFieldInitializers(INamedTypeSymbol type, Compilation compilation)
    {
        foreach (var member in type.GetMembers())
        {
            if (member.IsStatic || member is not (IFieldSymbol or IPropertySymbol))
            {
                continue;
            }

            if (RunsMoreInInitializer(member, compilation) ||
                (GetImplementationPart(member) is { } implementation &&
                 RunsMoreInInitializer(implementation, compilation)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool RunsMoreInInitializer(ISymbol member, Compilation compilation)
    {
        foreach (var reference in member.DeclaringSyntaxReferences)
        {
            var initializer = reference.GetSyntax() switch
            {
                VariableDeclaratorSyntax field => field.Initializer,
                PropertyDeclarationSyntax property => property.Initializer,
                _ => null
            };
            if (initializer is not null && RunsMoreThanPlainCode(initializer, compilation))
            {
                return true;
            }
        }

        return false;
    }

    private static bool RunsMoreThanPlainCode(SyntaxNode node, Compilation compilation)
    {
        if (compilation.GetCachedSemanticModel(node.SyntaxTree).GetOperation(node) is not { } root)
        {
            return true;
        }

        foreach (var operation in root.DescendantsAndSelf())
        {
            if (!IsPlain(operation, compilation))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPlain(IOperation operation, Compilation compilation) =>
        operation switch
        {
            IBinaryOperation binary => binary.OperatorMethod is null,
            IUnaryOperation unary => unary.OperatorMethod is null,
            IConversionOperation conversion => conversion.OperatorMethod is null,
            ICompoundAssignmentOperation compound => compound.OperatorMethod is null,
            IIncrementOrDecrementOperation step => step.OperatorMethod is null,
            IPropertyReferenceOperation use => IsPlainProperty(use.Property, compilation),
            _ => operation.Kind is OperationKind.MethodBody or OperationKind.ConstructorBody or OperationKind.Block
                or OperationKind.ExpressionStatement or OperationKind.Return or OperationKind.Conditional
                or OperationKind.Literal or OperationKind.DefaultValue or OperationKind.Parenthesized
                or OperationKind.SizeOf or OperationKind.AddressOf or OperationKind.ArrayElementReference
                or OperationKind.FieldReference or OperationKind.LocalReference or OperationKind.ParameterReference
                or OperationKind.InstanceReference or OperationKind.SimpleAssignment
                or OperationKind.VariableDeclarationGroup or OperationKind.VariableDeclaration
                or OperationKind.VariableDeclarator or OperationKind.VariableInitializer
                or OperationKind.FieldInitializer or OperationKind.PropertyInitializer
        };

    // A property without code of this compilation: an auto-property, or one of a library (ThreadIndex.X), which knows
    // no struct of the project
    private static bool IsPlainProperty(IPropertySymbol property, Compilation compilation) =>
        property.ContainingType.TypeKind is TypeKind.Struct or TypeKind.Class &&
        (ManagedTypeKeyedMembers.IsAutoProperty(property) ||
         (!property.ContainingType.IsGenericType &&
          !SymbolEqualityComparer.Default.Equals(property.ContainingAssembly, compilation.Assembly)));
}
