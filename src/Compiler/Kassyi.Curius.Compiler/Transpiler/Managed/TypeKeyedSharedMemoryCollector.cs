namespace Kassyi.Curius.Compiler.Transpiler.Managed;

using System;
using System.Collections.Immutable;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// Collects site keys of <c>SharedMemory&lt;T&gt;</c> creations written inside the members of generic structs (and of
/// the structs nested in them). Disambiguates shared memory slots across distinct closed generic struct types (#543).
/// </summary>
internal static class TypeKeyedSharedMemoryCollector
{
    public const string MethodName = CallerInfoSiteKey.ConstructorMemberName;

    /// <summary>
    /// Checks whether the syntax node is a candidate struct declaration: one that takes type parameters, or one
    /// nested in a type that does (<c>Outer&lt;T&gt;.Inner</c> is a type of its own for every <c>T</c>).
    /// </summary>
    public static bool IsCandidate(SyntaxNode node) =>
        node is StructDeclarationSyntax or RecordDeclarationSyntax
        {
            ClassOrStructKeyword.RawKind: (int)SyntaxKind.StructKeyword
        } && IsInsideGenericDeclaration(node);

    private static bool IsInsideGenericDeclaration(SyntaxNode node)
    {
        for (var current = node; current != null; current = current.Parent)
        {
            if (current is TypeDeclarationSyntax { TypeParameterList.Parameters.Count: > 0 })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Collects site keys of the shared memory creations inside the constructors and accessors of a generic struct, and
    /// the local functions and lambdas in them. A method is emitted once for the struct definition in every dialect, so
    /// its declarations are one buffer for all closed types and take no key.
    /// </summary>
    public static EquatableArray<ulong> Collect(GeneratorSyntaxContext context)
    {
        if (context.Node is not TypeDeclarationSyntax typeDecl)
        {
            return default;
        }

        var model = context.SemanticModel;
        if (model.GetDeclaredSymbol(typeDecl) is not INamedTypeSymbol { TypeKind: TypeKind.Struct } structSymbol ||
            !structSymbol.IsGenericType)
        {
            return default;
        }

        var builder = ImmutableArray.CreateBuilder<ulong>();
        var resolver = model.Compilation.Options.SourceReferenceResolver;
        // The predicate also runs on the declaration itself: a nested type is its own candidate, the declaration is not
        foreach (var node in typeDecl.DescendantNodes(
                     descendant => descendant == typeDecl || descendant is not TypeDeclarationSyntax))
        {
            // A dynamic declaration (a count that is not a C# constant) in an accessor is one region per declaration on
            // CUDA, whichever closed struct runs it (the slot table has one slot per declaration), so it takes no type
            // key here either; a constructor takes its key for a dynamic declaration too, as it always did
            if (node is BaseObjectCreationExpressionSyntax creation &&
                model.GetTypeSymbol(creation).IsSharedMemoryType() &&
                GetCallerMemberName(creation, model) is { } memberName &&
                (memberName == CallerInfoSiteKey.ConstructorMemberName || !IsDynamic(creation, model)))
            {
                builder.Add(CallerInfoSiteKey.ComputeSiteKey(
                    creation.SyntaxTree,
                    creation.Span,
                    memberName,
                    resolver));
            }
        }

        return builder.Count == 0 ? default : builder.ToImmutable().AsEquatableArray();
    }

    private static bool IsDynamic(BaseObjectCreationExpressionSyntax creation, SemanticModel model) =>
        DynamicSharedMemoryAnalysis.TryGetCount(creation, model, out _, out var constantCount) &&
        constantCount == null;

    // What [CallerMemberName] gives a creation: ".ctor" for a constructor, the property for an accessor (an indexer is
    // Item), the conversion or the truth operator for an operator; a local function or a lambda belongs to the member
    // around it. A method or any other operator has no name here: it takes no key
    private static string? GetCallerMemberName(SyntaxNode creation, SemanticModel model)
    {
        for (var current = creation.Parent; current != null; current = current.Parent)
        {
            switch (current)
            {
                case AccessorDeclarationSyntax accessor:
                    return model.GetDeclaredSymbol(accessor)?.AssociatedSymbol?.MetadataName;
                case ConstructorDeclarationSyntax constructor:
                    return constructor.Modifiers.Any(SyntaxKind.StaticKeyword)
                        ? null
                        : CallerInfoSiteKey.ConstructorMemberName;
                // A conversion and operator true / false run in the type-key scope of a use (op_Implicit, op_Explicit,
                // op_True, op_False); any other operator is emitted once for the definition and takes no key
                case ConversionOperatorDeclarationSyntax conversion:
                    return model.GetDeclaredSymbol(conversion)?.MetadataName;
                case OperatorDeclarationSyntax { OperatorToken.RawKind: (int)SyntaxKind.TrueKeyword or
                    (int)SyntaxKind.FalseKeyword } truthOperator:
                    return model.GetDeclaredSymbol(truthOperator)?.MetadataName;
                case BaseMethodDeclarationSyntax:
                    return null;
                case ArrowExpressionClauseSyntax { Parent: PropertyDeclarationSyntax property }:
                    return model.GetDeclaredSymbol(property)?.MetadataName;
                case ArrowExpressionClauseSyntax { Parent: IndexerDeclarationSyntax indexer }:
                    return model.GetDeclaredSymbol(indexer)?.MetadataName;
                case TypeDeclarationSyntax:
                    return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Computes the site key for a <c>SharedMemory&lt;T&gt;</c> creation in a constructor using FNV-1a 64.
    /// Matches <c>SharedMemory.ComputeSiteKey(filePath, lineNumber, ".ctor")</c> at runtime.
    /// </summary>
    public static ulong ComputeSiteKey(string filePath, int lineNumber) =>
        CallerInfoSiteKey.ComputeConstructorSiteKey(filePath, lineNumber);
}
