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
/// compilation; the types of a generic struct are given with its type arguments substituted. The same walk keeps the
/// conversions of a <c>ref struct</c> of another assembly that the bodies make
/// (<see cref="GetImportedRefStructConversions"/>).
/// </remarks>
internal static class StructBodyDependencies
{
    private static readonly PerCompilationSymbolCache<INamedTypeSymbol, BodyUses> s_uses = new();

    /// <summary>
    /// The types named in the emitted bodies of <paramref name="structSym"/> that are, or contain, a user struct (an
    /// array-like of one included); the struct itself is not listed. Each comes with the place of the first operation
    /// of that type, where a diagnostic about it is reported.
    /// </summary>
    public static ImmutableArray<(ITypeSymbol Type, Location Origin)> Get(INamedTypeSymbol structSym,
        Compilation compilation) =>
        GetUses(structSym, compilation).Types;

    /// <summary>
    /// The implicit conversions in the emitted bodies of <paramref name="structSym"/> that
    /// <see cref="ImportedStructMembers.IsImportedRefStructConversion"/> holds, each with the converted expression.
    /// </summary>
    public static ImmutableArray<(IMethodSymbol Conversion, Location Use)> GetImportedRefStructConversions(
        INamedTypeSymbol structSym, Compilation compilation) =>
        GetUses(structSym, compilation).ImportedRefStructConversions;

    private static BodyUses GetUses(INamedTypeSymbol structSym, Compilation compilation)
    {
        var cache = s_uses.For(compilation);
        return cache.TryGetValue(structSym, out var cached)
            ? cached
            : cache.GetOrAdd(structSym, Collect(structSym, compilation));
    }

    private static BodyUses Collect(INamedTypeSymbol structSym, Compilation compilation)
    {
        var definition = structSym.OriginalDefinition;
        var walk = new BodyWalk(compilation);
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
                AddMemberTypes(member, model, walk);
            }
        }

        var result = ImmutableArray.CreateBuilder<(ITypeSymbol Type, Location Origin)>(walk.Types.Count);
        foreach (var entry in walk.Types)
        {
            var type = entry.Key;
            if (StructTypeSubstitution.SubstituteTypeParameters(type, structSym, compilation) is { } substituted &&
                !type.IsEqualTo(definition) && !substituted.IsEqualTo(structSym))
            {
                result.Add((substituted, entry.Value));
            }
        }

        return new BodyUses(result.ToImmutable(), walk.Conversions.ToImmutable());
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
                method.AssociatedSymbol is IPropertySymbol property && StructAbiMembers.HasAccessorFunctions(property),
            MethodKind.Conversion => StructConversionEmitter.IsEmittedStructConversion(method, compilation) ||
                                     StructConversionEmitter.HasRefStructConversionBody(method, compilation),
            MethodKind.UserDefinedOperator => StructTruthOperatorEmitter.IsEmittedTruthOperator(method, compilation),
            _ => false
        };

    // The types of the syntax of one member that the device definition emits as code
    private static void AddMemberTypes(MemberDeclarationSyntax member, SemanticModel model, BodyWalk walk)
    {
        var compilation = walk.Compilation;
        switch (member)
        {
            case FieldDeclarationSyntax field when !field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                                                   !field.Modifiers.Any(SyntaxKind.ConstKeyword):
                foreach (var variable in field.Declaration.Variables)
                {
                    AddTypes(variable.Initializer, model, walk);
                }

                break;
            case PropertyDeclarationSyntax property when !property.Modifiers.Any(SyntaxKind.StaticKeyword):
                AddTypes(property.Initializer, model, walk);
                if (model.GetDeclaredSymbol(property) is { } propertySymbol &&
                    StructAbiMembers.HasAccessorFunctions(propertySymbol))
                {
                    AddTypes(property.ExpressionBody, model, walk);
                    foreach (var accessor in property.AccessorList?.Accessors ?? default)
                    {
                        AddTypes(accessor.Body, model, walk);
                        AddTypes(accessor.ExpressionBody, model, walk);
                    }
                }

                break;
            case ConstructorDeclarationSyntax constructor
                when model.GetDeclaredSymbol(constructor) is { } constructorSymbol &&
                     StructConstructorEmitter.IsEmittedStructConstructor(constructorSymbol, compilation):
                AddTypes(constructor.Initializer, model, walk);
                AddTypes(constructor.Body, model, walk);
                AddTypes(constructor.ExpressionBody, model, walk);
                break;
            case ConversionOperatorDeclarationSyntax conversion
                when model.GetDeclaredSymbol(conversion) is { } conversionSymbol &&
                     (StructConversionEmitter.IsEmittedStructConversion(conversionSymbol, compilation) ||
                      StructConversionEmitter.HasRefStructConversionBody(conversionSymbol, compilation)):
                AddTypes(conversion.Body, model, walk);
                AddTypes(conversion.ExpressionBody, model, walk);
                break;
            case OperatorDeclarationSyntax truthOperator
                when model.GetDeclaredSymbol(truthOperator) is { } operatorSymbol &&
                     StructTruthOperatorEmitter.IsEmittedTruthOperator(operatorSymbol, compilation):
                AddTypes(truthOperator.Body, model, walk);
                AddTypes(truthOperator.ExpressionBody, model, walk);
                break;
        }
    }

    // The types of the values and variables that the emitted code of body handles: the type of every operation (a
    // creation, a default value, a conversion, a call result, a local) and of every local it declares
    // [WHY] Operations rather than syntax: a type named only for a constant (Other.Value), as the receiver of a static
    // member (Other.Helper(x)) or inside nameof needs no definition, and a host-only struct named so must not get one
    private static void AddTypes(SyntaxNode? body, SemanticModel model, BodyWalk walk)
    {
        if (body != null && model.GetOperation(body) is { } operation)
        {
            AddOperationTypes(operation, walk);
        }
    }

    private static void AddOperationTypes(IOperation operation, BodyWalk walk)
    {
        // A constant (nameof included) is written as its value
        if (operation.ConstantValue.HasValue)
        {
            return;
        }

        var types = walk.Types;
        AddIfStructLike(operation.Type, operation, types);
        if (operation is IVariableDeclaratorOperation declarator)
        {
            AddIfStructLike(declarator.Symbol.Type, operation, types);
        }

        // An explicit cast is checked where it is written (CastExpressionTranspilerRule)
        if (operation is IConversionOperation { IsImplicit: true, Conversion.IsUserDefined: true } conversion &&
            (conversion.Conversion.MethodSymbol ?? conversion.OperatorMethod) is { } method &&
            ImportedStructMembers.IsImportedRefStructConversion(method, walk.Compilation))
        {
            walk.Conversions.Add((method, conversion.Syntax.GetLocation()));
        }

        foreach (var child in operation.ChildOperations)
        {
            AddOperationTypes(child, walk);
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

    // What the walk of the emitted bodies of one struct finds
    private readonly record struct BodyUses(
        ImmutableArray<(ITypeSymbol Type, Location Origin)> Types,
        ImmutableArray<(IMethodSymbol Conversion, Location Use)> ImportedRefStructConversions);

    private sealed class BodyWalk(Compilation compilation)
    {
        public Compilation Compilation { get; } = compilation;

        public Dictionary<ITypeSymbol, Location> Types { get; } = new(SymbolEqualityComparer.Default);

        public ImmutableArray<(IMethodSymbol Conversion, Location Use)>.Builder Conversions { get; } =
            ImmutableArray.CreateBuilder<(IMethodSymbol Conversion, Location Use)>();
    }
}
