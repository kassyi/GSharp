using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Kassyi.GSharp.Compiler.Diagnostics;
using Kassyi.GSharp.Compiler.Transpiler;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Classifies <c>Span&lt;T&gt;</c>, <c>ReadOnlySpan&lt;T&gt;</c>, <c>MemoryExtensions</c>, and <c>System.Array</c>
/// methods and properties by their Roslyn symbols (#731). Any member of those four types outside the allowlist is
/// classified as <c>Unsupported</c> so the transpiler and analyzer report <c>GSH0003</c> rather than emitting an
/// uncompilable C++ member call.
/// </summary>
internal static class SpanWriteClassifier
{
    /// <summary>
    /// Whether <paramref name="srcType"/> and <paramref name="dstType"/> are compatible 1-dimensional arrays for <c>Array.Copy</c>
    /// with identical element types.
    /// </summary>
    public static bool AreCompatibleArrayCopyOperands(ITypeSymbol? srcType, ITypeSymbol? dstType)
    {
        return srcType is IArrayTypeSymbol { Rank: 1 } srcArray &&
               dstType is IArrayTypeSymbol { Rank: 1 } dstArray &&
               SymbolEqualityComparer.Default.Equals(srcArray.ElementType, dstArray.ElementType);
    }

    /// <summary>Classifies an ordinary or reduced-extension method symbol.</summary>
    public static SpanMemberKind ClassifyMethod(IMethodSymbol? method)
    {
        if (method is null || method.MethodKind is not (MethodKind.Ordinary or MethodKind.ReducedExtension))
        {
            return SpanMemberKind.None;
        }

        var original = (method.ReducedFrom ?? method).OriginalDefinition;
        var owner = original.ContainingType;
        if (owner is null)
        {
            return SpanMemberKind.None;
        }

        if (IsWritableSpan(owner))
        {
            return ClassifyWritableSpanMethod(original);
        }

        if (owner.IsSpanOrReadOnlySpan())
        {
            return ClassifyReadOnlySpanMethod(original);
        }

        if (IsMemoryExtensions(owner))
        {
            return ClassifyMemoryExtensionsMethod(original);
        }

        if (owner.SpecialType == SpecialType.System_Array)
        {
            return SystemArrayMethods.Classify(original);
        }

        // [WHY] ImmutableArray<T> is an array view in device code, like an array; its AsSpan() is the view itself.
        // Its other members have no device form and are reported as calls the dialect does not implement (GSH0109)
        if (IsImmutableArray(owner))
        {
            return original is { Name: "AsSpan", IsStatic: false, Parameters.Length: 0 }
                ? SpanMemberKind.AsSpan0
                : SpanMemberKind.None;
        }

        return SpanMemberKind.None;
    }

    /// <summary>Classifies a property symbol on <c>Span&lt;T&gt;</c>, <c>ReadOnlySpan&lt;T&gt;</c>, or <c>System.Array</c>.</summary>
    public static SpanPropertyKind ClassifyProperty(IPropertySymbol? property)
    {
        if (property?.ContainingType is not { } owner)
        {
            return SpanPropertyKind.None;
        }

        if (owner.IsSpanOrReadOnlySpan())
        {
            return property.Name switch
            {
                "Length" when !property.IsStatic => SpanPropertyKind.Length,
                "IsEmpty" when !property.IsStatic => SpanPropertyKind.IsEmpty,
                "Empty" when property.IsStatic => SpanPropertyKind.Empty,
                _ => SpanPropertyKind.Unsupported,
            };
        }

        if (owner.SpecialType == SpecialType.System_Array)
        {
            return property is { Name: "Length", IsStatic: false }
                ? SpanPropertyKind.Length
                : SpanPropertyKind.Unsupported;
        }

        // [WHY] ImmutableArray<T> and Memory<T> are array views in device code: only these members have a device form
        // here; Length is mapped by the dialect and the others are reported where they are used
        if (property.IsStatic || !(IsImmutableArray(owner) || IsMemory(owner)))
        {
            return SpanPropertyKind.None;
        }

        return property.Name switch
        {
            "IsEmpty" => SpanPropertyKind.IsEmpty,
            "IsDefault" when IsImmutableArray(owner) => SpanPropertyKind.IsDefault,
            "IsDefaultOrEmpty" when IsImmutableArray(owner) => SpanPropertyKind.IsDefaultOrEmpty,
            _ => SpanPropertyKind.None,
        };
    }

    /// <summary>
    /// Whether <paramref name="method"/> is a pure span/array view operation (<c>Slice</c> or <c>AsSpan</c>) that does not
    /// mutate memory.
    /// </summary>
    public static bool IsPureViewMethod(IMethodSymbol method) =>
        ClassifyMethod(method) is
            SpanMemberKind.Slice1 or
            SpanMemberKind.Slice2 or
            SpanMemberKind.AsSpan0 or
            SpanMemberKind.AsSpan1 or
            SpanMemberKind.AsSpan2;

    /// <summary>
    /// Resolves a method symbol from <paramref name="node"/>, falling back to the first overload candidate when a method
    /// group has multiple overloads.
    /// </summary>
    public static IMethodSymbol? TryGetMethodSymbol(SyntaxNode node, SemanticModel semanticModel)
    {
        if (semanticModel.GetSymbol(node) is IMethodSymbol symbol)
        {
            return symbol;
        }

        if (!semanticModel.TryGetOriginalNode(node, out var original, out var targetModel))
        {
            return null;
        }

        var info = targetModel.GetSymbolInfo(original);
        return info.CandidateSymbols is [IMethodSymbol candidate, ..] ? candidate : null;
    }

    private static bool IsMemoryExtensions(INamedTypeSymbol type) =>
        type.Name == TypeConstants.MemoryExtensionsType &&
        type.ContainingNamespace.IsSystemNamespace();

    private static SpanMemberKind ClassifyWritableSpanMethod(IMethodSymbol original)
    {
        if (original.IsStatic || original.TypeParameters.Length != 0)
        {
            return SpanMemberKind.Unsupported;
        }

        var parameters = original.Parameters;
        return original.Name switch
        {
            "Fill" when parameters.Length == 1 && parameters[0].RefKind == RefKind.None => SpanMemberKind.Fill,
            "Clear" when parameters.Length == 0 => SpanMemberKind.Clear,
            "CopyTo" when parameters.Length == 1 &&
                          parameters[0].RefKind == RefKind.None &&
                          IsWritableSpan(parameters[0].Type) => SpanMemberKind.CopyTo,
            "TryCopyTo" when parameters.Length == 1 &&
                             parameters[0].RefKind == RefKind.None &&
                             IsWritableSpan(parameters[0].Type) => SpanMemberKind.TryCopyTo,
            "Slice" when parameters.Length == 1 && IsInt32Value(parameters[0]) => SpanMemberKind.Slice1,
            "Slice" when parameters.Length == 2 &&
                         IsInt32Value(parameters[0]) &&
                         IsInt32Value(parameters[1]) => SpanMemberKind.Slice2,
            _ => SpanMemberKind.Unsupported,
        };
    }

    private static SpanMemberKind ClassifyReadOnlySpanMethod(IMethodSymbol original)
    {
        if (original.IsStatic || original.TypeParameters.Length != 0)
        {
            return SpanMemberKind.Unsupported;
        }

        var parameters = original.Parameters;
        return original.Name switch
        {
            "CopyTo" when parameters.Length == 1 &&
                          parameters[0].RefKind == RefKind.None &&
                          IsWritableSpan(parameters[0].Type) => SpanMemberKind.CopyTo,
            "TryCopyTo" when parameters.Length == 1 &&
                             parameters[0].RefKind == RefKind.None &&
                             IsWritableSpan(parameters[0].Type) => SpanMemberKind.TryCopyTo,
            "Slice" when parameters.Length == 1 && IsInt32Value(parameters[0]) => SpanMemberKind.Slice1,
            "Slice" when parameters.Length == 2 &&
                         IsInt32Value(parameters[0]) &&
                         IsInt32Value(parameters[1]) => SpanMemberKind.Slice2,
            _ => SpanMemberKind.Unsupported,
        };
    }

    private static SpanMemberKind ClassifyMemoryExtensionsMethod(IMethodSymbol original)
    {
        if (!original.IsStatic)
        {
            return SpanMemberKind.Unsupported;
        }

        if (original.Name == "Sort")
        {
            return SpanMemberKind.Sort;
        }

        var parameters = original.Parameters;
        switch (original.Name)
        {
            case "Reverse" when original.TypeParameters.Length == 1 &&
                                parameters.Length == 1 &&
                                parameters[0].RefKind == RefKind.None &&
                                (IsWritableSpan(parameters[0].Type) || IsRank1Array(parameters[0].Type)):
                return SpanMemberKind.Reverse;

            case "CopyTo" when original.TypeParameters.Length == 1 &&
                               parameters.Length == 2 &&
                               parameters[0].RefKind == RefKind.None &&
                               IsRank1Array(parameters[0].Type) &&
                               parameters[1].RefKind == RefKind.None &&
                               IsWritableSpan(parameters[1].Type):
                return SpanMemberKind.CopyTo;

            case "AsSpan" when original.TypeParameters.Length == 1 &&
                               parameters.Length >= 1 &&
                               parameters[0].RefKind == RefKind.None &&
                               IsRank1Array(parameters[0].Type):
                return parameters.Length switch
                {
                    1 => SpanMemberKind.AsSpan0,
                    2 when IsInt32Value(parameters[1]) => SpanMemberKind.AsSpan1,
                    3 when IsInt32Value(parameters[1]) && IsInt32Value(parameters[2]) => SpanMemberKind.AsSpan2,
                    _ => SpanMemberKind.Unsupported,
                };

            default:
                return SpanMemberKind.Unsupported;
        }
    }

    private static bool IsInt32Value(IParameterSymbol parameter) =>
        parameter.RefKind == RefKind.None &&
        parameter.Type.SpecialType == SpecialType.System_Int32;

    private static bool IsImmutableArray(INamedTypeSymbol type) =>
        type is { IsGenericType: true, Name: "ImmutableArray" } &&
        type.ContainingNamespace.IsSystemCollectionsImmutable();

    private static bool IsMemory(INamedTypeSymbol type) =>
        type is { IsGenericType: true, Name: "Memory" or "ReadOnlyMemory" } &&
        type.ContainingNamespace.IsSystemNamespace();

    private static bool IsRank1Array(ITypeSymbol type) =>
        type is IArrayTypeSymbol { Rank: 1 };

    private static bool IsWritableSpan(ITypeSymbol? type) =>
        type is INamedTypeSymbol { IsGenericType: true, Name: TypeConstants.SpanType } named &&
        named.ContainingNamespace.IsSystemNamespace();

    /// <summary>
    /// Formats a diagnostic description for an unsupported method on a classified receiver type.
    /// </summary>
    public static string FormatUnsupportedMethod(IMethodSymbol symbol) =>
        $"Method '{symbol.ContainingType.Name}.{symbol.Name}'";

    /// <summary>
    /// Formats a diagnostic description for an unsupported property on a classified receiver type.
    /// </summary>
    public static string FormatUnsupportedProperty(IPropertySymbol symbol) =>
        $"Property '{symbol.ContainingType.Name}.{symbol.Name}'";

    /// <summary>
    /// Reports GSH0003 and emits an unsupported placeholder if <paramref name="node"/> refers to a span or array method
    /// without invoking it (#731, #1118).
    /// </summary>
    public static bool TryFailUninvoked(SyntaxNode node, ref TranspileContext context)
    {
        if ((node.Parent is not InvocationExpressionSyntax parentInvocation || parentInvocation.Expression != node) &&
            TryGetMethodSymbol(node, context.Query.SemanticModel) is { } uninvokedMethod &&
            ClassifyMethod(uninvokedMethod) != SpanMemberKind.None)
        {
            context.Reporter.Fail(
                GSharpDiagnostics.UnsupportedSyntax,
                node,
                FormatUnsupportedMethod(uninvokedMethod));
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return true;
        }

        return false;
    }
}
