using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// The types named in the bodies that the device definition of a struct emits: the constructors written as factory
/// functions with the instance member initializers they run, the accessors of the computed properties, and the
/// conversion and truth operators emitted after the struct.
/// </summary>
/// <remarks>
/// [WHY] A struct whose constructor creates another struct needs that struct's definition and constructor function in
/// front of its own, although no field and no kernel names it (#1158). The bodies are walked once per struct and
/// compilation; the types of a generic struct are given with its type arguments substituted.
/// </remarks>
internal static class StructBodyDependencies
{
    private static readonly PerCompilationSymbolCache<INamedTypeSymbol, ImmutableArray<(ITypeSymbol Type, Location Origin)>>
        s_types = new();

    /// <summary>
    /// The types named in the emitted bodies of <paramref name="structSym"/> that are, or contain, a user struct (an
    /// array-like of one included); the struct itself is not listed. Each comes with the place of the first operation
    /// of that type, where a diagnostic about it is reported.
    /// </summary>
    public static ImmutableArray<(ITypeSymbol Type, Location Origin)> Get(INamedTypeSymbol structSym,
        Compilation compilation)
    {
        var cache = s_types.For(compilation);
        return cache.TryGetValue(structSym, out var cached)
            ? cached
            : cache.GetOrAdd(structSym, Collect(structSym, compilation));
    }

    private static ImmutableArray<(ITypeSymbol Type, Location Origin)> Collect(INamedTypeSymbol structSym,
        Compilation compilation)
    {
        var definition = structSym.OriginalDefinition;
        var types = new Dictionary<ITypeSymbol, Location>(SymbolEqualityComparer.Default);
        foreach (var reference in definition.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is not TypeDeclarationSyntax declaration ||
                !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
            {
                continue;
            }

            var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
            foreach (var member in declaration.Members)
            {
                AddMemberTypes(member, model, compilation, types);
            }
        }

        var result = ImmutableArray.CreateBuilder<(ITypeSymbol Type, Location Origin)>(types.Count);
        foreach (var entry in types)
        {
            var type = entry.Key;
            if (StructTypeSubstitution.SubstituteTypeParameters(type, structSym, compilation) is { } substituted &&
                !type.IsEqualTo(definition) && !substituted.IsEqualTo(structSym))
            {
                result.Add((substituted, entry.Value));
            }
        }

        return result.ToImmutable();
    }

    /// <summary>
    /// Whether <paramref name="method"/> is a body that the device definition of its struct emits: an emitted
    /// constructor, the accessor of a computed property, an emitted conversion, or an emitted truth operator. Another
    /// method of the struct is a device function of its own, or host code.
    /// </summary>
    public static bool IsEmittedBody(IMethodSymbol method, Compilation compilation) =>
        method.MethodKind switch
        {
            MethodKind.Constructor => StructConstructorEmitter.IsEmittedStructConstructor(method, compilation),
            MethodKind.PropertyGet or MethodKind.PropertySet =>
                method.AssociatedSymbol is IPropertySymbol property && StructPropertyEmitter.HasAccessorFunctions(property),
            MethodKind.Conversion => StructConversionEmitter.IsEmittedStructConversion(method, compilation) ||
                                     StructConversionEmitter.HasRefStructConversionBody(method, compilation),
            MethodKind.UserDefinedOperator => StructTruthOperatorEmitter.IsEmittedTruthOperator(method, compilation),
            _ => false
        };

    // The types of the syntax of one member that the device definition emits as code
    private static void AddMemberTypes(MemberDeclarationSyntax member, SemanticModel model, Compilation compilation,
        Dictionary<ITypeSymbol, Location> types)
    {
        switch (member)
        {
            case FieldDeclarationSyntax field when !field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                                                   !field.Modifiers.Any(SyntaxKind.ConstKeyword):
                foreach (var variable in field.Declaration.Variables)
                {
                    AddTypes(variable.Initializer, model, types);
                }

                break;
            case PropertyDeclarationSyntax property when !property.Modifiers.Any(SyntaxKind.StaticKeyword):
                AddTypes(property.Initializer, model, types);
                if (model.GetDeclaredSymbol(property) is { } propertySymbol &&
                    StructAbiMembers.HasAccessorFunctions(propertySymbol))
                {
                    AddTypes(property.ExpressionBody, model, types);
                    foreach (var accessor in property.AccessorList?.Accessors ?? default)
                    {
                        AddTypes(accessor.Body, model, types);
                        AddTypes(accessor.ExpressionBody, model, types);
                    }
                }

                break;
            case IndexerDeclarationSyntax indexer when model.GetDeclaredSymbol(indexer) is { } indexerSymbol &&
                                                       IndexerAccessorCall.HasAccessorFunctions(indexerSymbol):
                AddTypes(indexer.ExpressionBody, model, types);
                foreach (var accessor in indexer.AccessorList?.Accessors ?? default)
                {
                    AddTypes(accessor.Body, model, types);
                    AddTypes(accessor.ExpressionBody, model, types);
                }

                break;
            case ConstructorDeclarationSyntax constructor
                when model.GetDeclaredSymbol(constructor) is { } constructorSymbol &&
                     StructConstructorEmitter.IsEmittedStructConstructor(constructorSymbol, compilation):
                AddTypes(constructor.Initializer, model, types);
                AddTypes(constructor.Body, model, types);
                AddTypes(constructor.ExpressionBody, model, types);
                break;
            case ConversionOperatorDeclarationSyntax conversion
                when model.GetDeclaredSymbol(conversion) is { } conversionSymbol &&
                     (StructConversionEmitter.IsEmittedStructConversion(conversionSymbol, compilation) ||
                      StructConversionEmitter.HasRefStructConversionBody(conversionSymbol, compilation)):
                AddTypes(conversion.Body, model, types);
                AddTypes(conversion.ExpressionBody, model, types);
                break;
            case OperatorDeclarationSyntax truthOperator
                when model.GetDeclaredSymbol(truthOperator) is { } operatorSymbol &&
                     StructTruthOperatorEmitter.IsEmittedTruthOperator(operatorSymbol, compilation):
                AddTypes(truthOperator.Body, model, types);
                AddTypes(truthOperator.ExpressionBody, model, types);
                break;
        }
    }

    // The types of the values and variables that the emitted code of body handles: the type of every operation (a
    // creation, a default value, a conversion, a call result, a local) and of every local it declares
    // [WHY] Operations rather than syntax: a type named only for a constant (Other.Value), as the receiver of a static
    // member (Other.Helper(x)) or inside nameof needs no definition, and a host-only struct named so must not get one
    private static void AddTypes(SyntaxNode? body, SemanticModel model, Dictionary<ITypeSymbol, Location> types)
    {
        if (body != null && model.GetOperation(body) is { } operation)
        {
            AddOperationTypes(operation, types);
        }
    }

    private static void AddOperationTypes(IOperation operation, Dictionary<ITypeSymbol, Location> types)
    {
        // A constant (nameof included) is written as its value
        if (operation.ConstantValue.HasValue)
        {
            return;
        }

        AddIfStructLike(operation.Type, operation, types);
        if (operation is IVariableDeclaratorOperation declarator)
        {
            AddIfStructLike(declarator.Symbol.Type, operation, types);
        }

        foreach (var child in operation.ChildOperations)
        {
            AddOperationTypes(child, types);
        }
    }

    // A type that is, or after the substitution of a type parameter can be, a user struct or an array-like of one
    private static void AddIfStructLike(ITypeSymbol? type, IOperation operation, Dictionary<ITypeSymbol, Location> types)
    {
        var element = type.TryGetArrayLikeElementType(out var elementType) ? elementType : type;
        if (type != null &&
            (element is ITypeParameterSymbol ||
             (element is INamedTypeSymbol named && EmittedUserTypes.IsEmittedUserType(named))) &&
            !types.ContainsKey(type))
        {
            types[type] = operation.Syntax.GetLocation();
        }
    }
}
