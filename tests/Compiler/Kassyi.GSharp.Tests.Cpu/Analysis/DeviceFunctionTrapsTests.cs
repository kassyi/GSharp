#nullable enable
namespace Kassyi.GSharp.Tests.Shared.Analysis;

/// <summary>
/// Verifies what <see cref="DeviceFunctionTraps"/> says a call of a function may raise: nothing (no exception C#
/// defines), or an exception.
/// </summary>
[Category(TestCategory.Compiler)]
public class DeviceFunctionTrapsTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analysis/DeviceFunctionTrapCases.cs")
    );

    private static readonly Lazy<MetadataReference> s_library = new(static () =>
        DeviceLibraryBuilder.Build("DeviceExportLibrary", null,
            RoslynTestUtility.ReadTestCase("Generators/DeviceExportLibrary.cs")));

    private static readonly Lazy<MetadataReference> s_oldLibrary = new(static () =>
        DeviceLibraryBuilder.BuildWithoutMayThrowTrait("DeviceExportLibrary", null,
            RoslynTestUtility.ReadTestCase("Generators/DeviceExportLibrary.cs")));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Square")]
    [InlineData("LocalsOnly")]
    [InlineData("CallsQuiet")]
    [InlineData("CallsQuietTwice")]
    [InlineData("DivideByConstant")]
    [InlineData("Branches")]
    [InlineData("SwitchWithDiscard")]
    [InlineData("Root")]
    [InlineData("Barrier")]
    [InlineData("Atomic")]
    [InlineData("LambdaNotCalled")]
    [InlineData("LocalFunction")]
    [InlineData("Sum")]
    [InlineData("WidensEachElement")]
    [InlineData("ReadsLiteralLength")]
    [InlineData("ReadsConstantStatic")]
    public void MayThrow_FunctionWithoutAnyCheck_IsFalse(string name) =>
        Assert.False(DeviceFunctionTraps.MayThrow(GetMethod("TrapCases.Traps", name), s_compilation));

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("DivideByVariable")]
    [InlineData("ReadsElement")]
    [InlineData("Throws")]
    [InlineData("ThrowExpression")]
    [InlineData("ReadsNullableValue")]
    [InlineData("UnwrapsNullable")]
    [InlineData("LambdaThrows")]
    [InlineData("LocalFunctionThrows")]
    [InlineData("SwitchWithoutDiscard")]
    [InlineData("SumOfNullable")]
    [InlineData("AbsOfInteger")]
    [InlineData("ReadsStringLength")]
    [InlineData("ReadsOptionalStringLength")]
    [InlineData("Clamped")]
    [InlineData("ClampedFloat")]
    [InlineData("ReadsBadStatic")]
    [InlineData("ConvertsAtTheRoot")]
    [InlineData("ConvertsInAReturn")]
    [InlineData("CoalescesThroughTheOperator")]
    [InlineData("NarrowsEachElement")]
    public void MayThrow_FunctionWithACheck_IsTrue(string name) =>
        Assert.True(DeviceFunctionTraps.MayThrow(GetMethod("TrapCases.Traps", name), s_compilation));

    // A call of a function that may throw may throw, through any number of calls
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("CallsThrower")]
    [InlineData("CallsCallsThrower")]
    public void MayThrow_CallOfAFunctionThatMayThrow_IsTrue(string name) =>
        Assert.True(DeviceFunctionTraps.MayThrow(GetMethod("TrapCases.Traps", name), s_compilation));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Ping")]
    [InlineData("Pong")]
    public void MayThrow_CallCycle_IsTrue(string name) =>
        Assert.True(DeviceFunctionTraps.MayThrow(GetMethod("TrapCases.Traps", name), s_compilation));

    // The callee reads the array without a check; the call checks it, earlier than C# does
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CallMayThrow_ArrayParameterThatTheCallChecks_IsTrue()
    {
        var length = GetMethod("TrapCases.Traps", "IgnoresArray");

        Assert.False(DeviceFunctionTraps.MayThrow(length, s_compilation));
        Assert.True(DeviceFunctionTraps.CallMayThrow(length, s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CallMayThrow_FunctionWithoutAnyCheck_IsFalse() =>
        Assert.False(DeviceFunctionTraps.CallMayThrow(GetMethod("TrapCases.Traps", "Square"), s_compilation));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void MayThrow_StructConstructor_FollowsItsBody()
    {
        Assert.False(DeviceFunctionTraps.MayThrow(GetConstructor("TrapCases.Counter", 1), s_compilation));
        Assert.True(DeviceFunctionTraps.MayThrow(GetConstructor("TrapCases.Divided", 2), s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MayThrow_ChainedConstructor_IncludesTheConstructorItCalls() =>
        Assert.True(DeviceFunctionTraps.MayThrow(GetConstructor("TrapCases.Chained", 1), s_compilation));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MayThrow_PrimaryConstructor_IncludesMemberInitializers() =>
        Assert.True(DeviceFunctionTraps.MayThrow(GetConstructor("TrapCases.Seeded", 2), s_compilation));

    // Roslyn hangs the implicit conversion of an initializer above its expression: the walk starts at the initializer
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MayThrow_InitializerConvertedByAnOperator_IsTrue() =>
        Assert.True(DeviceFunctionTraps.MayThrow(GetConstructor("TrapCases.Celsius", 0), s_compilation));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    // Only floating-point math is known by declaration: Math.Max(int, int) has no check, and still counts
    [InlineData("System.Math", "Max", new[] { SpecialType.System_Int32, SpecialType.System_Int32 }, true)]
    [InlineData("System.MathF", "Sqrt", new[] { SpecialType.System_Single }, false)]
    [InlineData("System.Math", "Abs", new[] { SpecialType.System_Int32 }, true)]
    // Clamp throws ArgumentException when min is greater than max, floating-point values included
    [InlineData("System.Math", "Clamp", new[] { SpecialType.System_Double, SpecialType.System_Double, SpecialType.System_Double }, true)]
    [InlineData("System.Math", "Clamp", new[] { SpecialType.System_Single, SpecialType.System_Single, SpecialType.System_Single }, true)]
    [InlineData("System.Double", "Clamp", new[] { SpecialType.System_Double, SpecialType.System_Double, SpecialType.System_Double }, true)]
    [InlineData("Kassyi.GSharp.Core.Gpu", "SyncThreads", new SpecialType[0], false)]
    [InlineData("Kassyi.GSharp.Core.Gpu", "AddWithCarry", new[] { SpecialType.System_UInt32, SpecialType.System_UInt32, SpecialType.System_UInt64 }, true)]
    public void MayThrow_FunctionWithoutBody_ByDeclaration(string type, string name, SpecialType[] parameters,
        bool mayThrow)
    {
        var method = GetType(type)
            .GetMembers(name)
            .OfType<IMethodSymbol>()
            .First(m => m.Parameters.Select(static p => p.Type.SpecialType).SequenceEqual(parameters));
        Assert.Equal(mayThrow, DeviceFunctionTraps.MayThrow(method, s_compilation));
    }

    // A constructor without a body stores its arguments only for Nullable<T> and the floating-point vector types; the
    // span constructor over an array checks the range
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("System.Nullable`1", 1, false)]
    [InlineData("System.Numerics.Vector2", 2, false)]
    [InlineData("System.Span`1", 3, true)]
    public void MayThrow_ConstructorWithoutBody_ByDeclaration(string type, int parameters, bool mayThrow) =>
        Assert.Equal(mayThrow, DeviceFunctionTraps.MayThrow(GetConstructor(type, parameters), s_compilation));

    // The record of the library says it; a library of an older G# has none, and its functions may throw
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("TakeOne", false)]
    [InlineData("ReadAndClear", true)]
    [InlineData("Twice", false)]
    public void MayThrow_FunctionOfALibrary_ReadsTheRecord(string name, bool mayThrow)
    {
        var compilation = DeviceLibraryBuilder.CreateConsumer(ConsumerSource, s_library.Value);
        Assert.Equal(mayThrow, DeviceFunctionTraps.MayThrow(GetLibraryMethod(compilation, name), compilation));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("TakeOne")]
    [InlineData("ReadAndClear")]
    [InlineData("Twice")]
    public void MayThrow_FunctionOfALibraryWithoutTheTrait_IsTrue(string name)
    {
        var compilation = DeviceLibraryBuilder.CreateConsumer(ConsumerSource, s_oldLibrary.Value);
        Assert.True(DeviceFunctionTraps.MayThrow(GetLibraryMethod(compilation, name), compilation));
    }

    private const string ConsumerSource = "class Consumer { }";

    private static IMethodSymbol GetLibraryMethod(Compilation compilation, string name) =>
        (compilation.GetTypeByMetadataName("DeviceExportCase.LibMath") ??
         throw new InvalidOperationException("The library does not hold LibMath."))
        .GetMembers(name)
        .OfType<IMethodSymbol>()
        .First();

    private static IMethodSymbol GetMethod(string type, string name) =>
        GetType(type).GetMembers(name).OfType<IMethodSymbol>().First();

    private static IMethodSymbol GetConstructor(string type, int parameters) =>
        GetType(type).InstanceConstructors.First(c => c.Parameters.Length == parameters);

    private static INamedTypeSymbol GetType(string metadataName) =>
        s_compilation.GetTypeByMetadataName(metadataName) ??
        throw new InvalidOperationException($"Type '{metadataName}' not found.");
}
