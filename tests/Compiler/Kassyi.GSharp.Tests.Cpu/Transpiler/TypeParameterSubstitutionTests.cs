#nullable enable

using Kassyi.GSharp.Compiler.Instantiation;
using static Kassyi.GSharp.Compiler.Semantics.TypeParameterSubstitution;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>
/// <see cref="TypeParameterSubstitution"/> rebuilds a nested generic type from its <c>ConstructedFrom</c>, so that the
/// type arguments of an already constructed containing type survive, and returns a type that nothing changes as the
/// same symbol.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class TypeParameterSubstitutionTests
{
    private const string Namespace = "Kassyi.GSharp.Tests.TestCases.TypeParameterSubstitution.";

    private static readonly Lazy<Compilation> s_compilation = new(static () =>
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Transpiler/TypeParameterSubstitution.cs"));
        var errors = compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        return compilation;
    });

    public enum Entrance
    {
        InstanceSymbolMap,
        TypeArgumentMap,
        StructTypeSubstitution,
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(Entrance.InstanceSymbolMap)]
    [InlineData(Entrance.TypeArgumentMap)]
    [InlineData(Entrance.StructTypeSubstitution)]
    public void Substitute_NestedGenericInConstructedOuter_KeepsTheOuterTypeArguments(Entrance entrance)
    {
        var compilation = s_compilation.Value;
        var text = compilation.GetSpecialType(SpecialType.System_String);
        var expected = Nested(Type("Outer`1").Construct(Int32()), "Inner", text);

        var actual = SubstituteThrough(entrance, text);

        Assert.Equal(expected, actual, SymbolEqualityComparer.Default);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(Entrance.InstanceSymbolMap)]
    [InlineData(Entrance.TypeArgumentMap)]
    public void Substitute_ArrayOfNestedGenericInConstructedOuter_KeepsTheOuterTypeArguments(Entrance entrance)
    {
        var compilation = s_compilation.Value;
        var text = compilation.GetSpecialType(SpecialType.System_String);
        var arrayType = Probe().Parameters[1].Type;

        var actual = entrance == Entrance.InstanceSymbolMap
            ? new InstanceSymbolMap(GenericInstance.Of(Probe().Construct(text)), compilation).Substitute(arrayType)
            : TypeArgumentMap.Of(Probe().Construct(text)).Substitute(arrayType);

        // TypeArgumentMap has no compilation to create an array with: it leaves the array as it is
        var inner = Nested(Type("Outer`1").Construct(Int32()), "Inner", text);
        var expected = entrance == Entrance.InstanceSymbolMap ? compilation.CreateArrayTypeSymbol(inner) : arrayType;
        Assert.Equal(expected, actual, SymbolEqualityComparer.Default);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void SubstituteNamed_OuterTypeParameterOfNestedType_TakesTheOuterArgument()
    {
        var innerDefinition = Type("Outer`1").GetTypeMembers("Inner", 1).Single();
        var lookup = Lookup((Type("Outer`1").TypeParameters[0], Int32()), (innerDefinition.TypeParameters[0], Int64()));

        var actual = SubstituteNamed(innerDefinition, lookup, null);

        var expected = Nested(Type("Outer`1").Construct(Int32()), "Inner", Int64());
        Assert.Equal(expected, actual, SymbolEqualityComparer.Default);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(Entrance.InstanceSymbolMap)]
    [InlineData(Entrance.TypeArgumentMap)]
    public void Substitute_NonGenericNestedTypeOfOpenOuter_TakesTheOuterArgument(Entrance entrance)
    {
        var plainType = Probe().Parameters[3].Type;
        var text = s_compilation.Value.GetSpecialType(SpecialType.System_Int32);
        var constructed = Probe().Construct(text);

        var actual = entrance == Entrance.InstanceSymbolMap
            ? new InstanceSymbolMap(GenericInstance.Of(constructed), s_compilation.Value).Substitute(plainType)
            : TypeArgumentMap.Of(constructed).Substitute(plainType);

        var expected = Type("Outer`1").Construct(Int32()).GetTypeMembers("Plain", 0).Single();
        Assert.Equal(expected, actual, SymbolEqualityComparer.Default);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SubstituteNamed_ThreeLevelsOfNesting_KeepsEveryLevel()
    {
        var bytes = s_compilation.Value.GetSpecialType(SpecialType.System_Byte);
        var deepType = Probe().Parameters[2].Type;

        var actual = TypeArgumentMap.Of(Probe().Construct(bytes)).Substitute(deepType);

        var mid = Nested(Type("Deep`1").Construct(Int32()), "Mid", bytes);
        var expected = Nested(mid, "Leaf", Int64());
        Assert.Equal(expected, actual, SymbolEqualityComparer.Default);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SubstituteNamed_InnerShadowsOuterParameterName_KeepsThemApart()
    {
        var hider = Type("Hider`1");
        var innerDefinition = hider.GetTypeMembers("Inner", 1).Single();
        var lookup = Lookup((hider.TypeParameters[0], Int32()), (innerDefinition.TypeParameters[0], Int64()));

        var actual = SubstituteNamed(innerDefinition, lookup, null);

        var expected = Nested(hider.Construct(Int32()), "Inner", Int64());
        Assert.Equal(expected, actual, SymbolEqualityComparer.Default);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Substitute_NothingMapped_ReturnsTheSameReference()
    {
        var compilation = s_compilation.Value;
        var closed = Type("Uses").GetMembers("Closed").OfType<IMethodSymbol>().Single();
        var lookup = Lookup((Type("Outer`1").TypeParameters[0], Int64()));

        foreach (var parameter in closed.Parameters.Take(3))
        {
            Assert.Same(parameter.Type, Substitute(parameter.Type, lookup, compilation));
        }

        // The type argument of the outer type is a type parameter that the lookup does not map
        var unmapped = Lookup((Type("Hider`1").TypeParameters[0], Int64()));
        var nested = Probe().Parameters[0].Type;
        Assert.Same(nested, Substitute(nested, unmapped, compilation));
    }

    // InstanceSymbolMap.DependsOnTypeParameter tells a type that did not change by its reference, so every entrance has to
    // return the type it was given when it holds no type parameter
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(Entrance.InstanceSymbolMap)]
    [InlineData(Entrance.TypeArgumentMap)]
    [InlineData(Entrance.StructTypeSubstitution)]
    public void Substitute_TypeWithoutTypeParameters_ReturnsTheSameReferenceThroughEachEntrance(Entrance entrance)
    {
        var compilation = s_compilation.Value;
        var closed = Type("Uses").GetMembers("Closed").OfType<IMethodSymbol>().Single().Parameters[0].Type;
        var argument = Int64();
        var actual = entrance switch
        {
            Entrance.InstanceSymbolMap => new InstanceSymbolMap(
                GenericInstance.Of(Probe().Construct(argument)), compilation).Substitute(closed),
            Entrance.TypeArgumentMap => TypeArgumentMap.Of(Probe().Construct(argument)).Substitute(closed),
            _ => StructTypeSubstitution.SubstituteTypeParameters(closed, Type("Holder`1").Construct(argument),
                compilation),
        };

        Assert.Same(closed, actual);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Substitute_ArrayWithoutCompilation_ReturnsTheSameReference()
    {
        var arrayType = Probe().Parameters[4].Type;
        var lookup = Lookup((Probe().TypeParameters[0], Int64()));

        Assert.Same(arrayType, Substitute(arrayType, lookup, null));
        Assert.Equal(
            s_compilation.Value.CreateArrayTypeSymbol(Int64()),
            Substitute(arrayType, lookup, s_compilation.Value),
            SymbolEqualityComparer.Default
        );
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Substitute_MultiDimensionalArray_KeepsTheRank()
    {
        var matrix = Probe().Parameters[5].Type;
        var lookup = Lookup((Probe().TypeParameters[0], Int64()));

        var actual = Substitute(matrix, lookup, s_compilation.Value);

        Assert.Equal(
            s_compilation.Value.CreateArrayTypeSymbol(Int64(), 2),
            actual,
            SymbolEqualityComparer.Default
        );
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void SubstituteTypeParameters_StructNestedInConstructedClass_TakesTheTypeArgumentOfTheClass()
    {
        var closed = Type("Uses").GetMembers("Closed").OfType<IMethodSymbol>().Single().Parameters[4].Type;
        var closedBox = Assert.IsAssignableFrom<INamedTypeSymbol>(closed);
        var valueType = closedBox.OriginalDefinition.GetMembers("Value").OfType<IFieldSymbol>().Single().Type;

        var actual = StructTypeSubstitution.SubstituteTypeParameters(valueType, closedBox, s_compilation.Value);

        Assert.Equal(Int32(), actual, SymbolEqualityComparer.Default);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void FindCorrespondingMember_MethodOfNestedGeneric_FindsTheConstructedMember()
    {
        var innerDefinition = Type("Outer`1").GetTypeMembers("Inner", 1).Single();
        var definitionMethod = innerDefinition.GetMembers("Twice").Single();
        var constructed = Nested(Type("Outer`1").Construct(Int32()), "Inner", Int64());

        var member = FindCorrespondingMember(constructed, definitionMethod);

        Assert.NotNull(member);
        Assert.Equal(constructed, member.ContainingType, SymbolEqualityComparer.Default);
        Assert.Equal(definitionMethod, member.OriginalDefinition, SymbolEqualityComparer.Default);
    }

    private static ITypeSymbol SubstituteThrough(Entrance entrance, ITypeSymbol argument)
    {
        var compilation = s_compilation.Value;
        switch (entrance)
        {
            case Entrance.InstanceSymbolMap:
                return new InstanceSymbolMap(GenericInstance.Of(Probe().Construct(argument)), compilation)
                    .Substitute(Probe().Parameters[0].Type);
            case Entrance.TypeArgumentMap:
                return TypeArgumentMap.Of(Probe().Construct(argument)).Substitute(Probe().Parameters[0].Type);
            default:
                var holder = Type("Holder`1");
                var fieldType = holder.GetMembers("Field").OfType<IFieldSymbol>().Single().Type;
                return StructTypeSubstitution.SubstituteTypeParameters(fieldType, holder.Construct(argument),
                           compilation)
                       ?? throw new InvalidOperationException("The field type was lost.");
        }
    }

    private static DictionaryTypeArguments Lookup(params (ITypeParameterSymbol Parameter, ITypeSymbol Argument)[] pairs)
    {
        var map = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var (parameter, argument) in pairs)
        {
            map[parameter] = argument;
        }

        return new DictionaryTypeArguments(map);
    }

    private static INamedTypeSymbol Nested(INamedTypeSymbol container, string name, ITypeSymbol argument) =>
        container.GetTypeMembers(name, 1).Single().Construct(argument);

    private static INamedTypeSymbol Type(string metadataName) =>
        s_compilation.Value.GetTypeByMetadataName(Namespace + metadataName)
        ?? throw new InvalidOperationException(metadataName + " is not declared.");

    private static IMethodSymbol Probe() =>
        Type("Uses").GetMembers("Probe").OfType<IMethodSymbol>().Single();

    private static ITypeSymbol Int32() => s_compilation.Value.GetSpecialType(SpecialType.System_Int32);

    private static ITypeSymbol Int64() => s_compilation.Value.GetSpecialType(SpecialType.System_Int64);
}
