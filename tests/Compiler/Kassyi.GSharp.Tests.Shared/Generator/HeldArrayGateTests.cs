namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// Verifies that only a kernel whose caller can see an array it assigns (a <c>ref</c> / <c>out</c> struct that holds an
/// array, an array of such structs, a struct that holds an array of such elements, or a <c>ref</c> array of the element
/// type a struct argument holds) gets the launch code that records and resolves the arrays of the
/// launch, and that every other launch is the one without it.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class HeldArrayGateTests
{
    private static readonly string s_shapes = RoslynTestUtility.ReadTestCase("Generator/HeldArrayGate_Shapes.cu.cs");

    // The names that only the resolving launch code writes
    private static readonly string[] s_resolvingNames =
    [
        "HeldArrayResolution", "launchArrays", "HostArrayRegions", "__gsharp_host_arrays", "ThrowIfUnresolved"
    ];

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu", "ByValue")]
    [InlineData("Cuda", "ByValue")]
    [InlineData("Cpu", "InStruct")]
    [InlineData("Cuda", "InStruct")]
    [InlineData("Cpu", "RefArrayOfOtherType")]
    [InlineData("Cuda", "RefArrayOfOtherType")]
    [InlineData("Cpu", "ReadOnlyHolders")]
    [InlineData("Cuda", "ReadOnlyHolders")]
    [InlineData("Cpu", "InConverted")]
    [InlineData("Cuda", "InConverted")]
    [InlineData("Cpu", "ByValueConverted")]
    [InlineData("Cuda", "ByValueConverted")]
    [InlineData("Cpu", "NullableConverted")]
    [InlineData("Cuda", "NullableConverted")]
    public void UnobservableAssignment_AnyDialect_WritesNoResolution(string dialect, string kernelClass)
    {
        var wrapper = Wrapper(dialect, kernelClass);

        foreach (var name in s_resolvingNames)
        {
            Assert.DoesNotContain(name, wrapper, StringComparison.Ordinal);
        }
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu", "RefStruct")]
    [InlineData("Cuda", "RefStruct")]
    [InlineData("Cpu", "ArrayOfHolders")]
    [InlineData("Cuda", "ArrayOfHolders")]
    [InlineData("Cpu", "ByValueBag")]
    [InlineData("Cuda", "ByValueBag")]
    [InlineData("Cpu", "RefArrayHeld")]
    [InlineData("Cuda", "RefArrayHeld")]
    [InlineData("Cpu", "DeepRef")]
    [InlineData("Cuda", "DeepRef")]
    public void ObservableAssignment_AnyDialect_ResolvesHeldArrays(string dialect, string kernelClass)
    {
        var launcher = LauncherBody(Wrapper(dialect, kernelClass), "LaunchRun(");

        // The launcher itself resolves: it passes the launch's arrays and reports an array it could not find
        Assert.Contains("ThrowIfUnresolved", launcher, StringComparison.Ordinal);
    }

    // The by-value launcher of a class whose other kernel resolves calls the overload that takes no launch arrays
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void MixedClass_ByValueLauncher_CallsTheOverloadWithoutLaunchArrays(string dialect)
    {
        var wrapper = Wrapper(dialect, "Mixed");
        var byValue = LauncherBody(wrapper, "LaunchRunByValue(");
        var byRef = LauncherBody(wrapper, "LaunchRunByRef(");

        Assert.Contains("Unmarshal_", byValue, StringComparison.Ordinal);
        foreach (var name in s_resolvingNames)
        {
            Assert.DoesNotContain(name, byValue, StringComparison.Ordinal);
        }

        Assert.Contains("ThrowIfUnresolved", byRef, StringComparison.Ordinal);
    }

    // The CPU launcher pins a converted T[] argument's shadow before the structs are marshaled only when another
    // parameter's type can hold a T[] of its element type
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LeavesBesideBags", true)]
    [InlineData("TwoLeafArrays", false)]
    public void EarlyRecord_OtherParameterTypes_PinsOnlyAnArrayAnotherCanHold(string kernelClass, bool recordsEarly)
    {
        var launcher = LauncherBody(Wrapper("Cpu", kernelClass), "LaunchRun(");

        Assert.Equal(recordsEarly, launcher.Contains("GCHandle.Alloc(__gsharp_shadow_", StringComparison.Ordinal));
    }

    // The text of the generated class, after checking that the whole output compiles
    private static string Wrapper(string dialect, string kernelClass)
    {
        var (_, output, diagnostics) = GeneratorTestRunner.RunGenerator(s_shapes, dialect);
        var errors = diagnostics
            .Concat(output.GetDiagnostics())
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        return output.SyntaxTrees
            .Single(t => t.FilePath.EndsWith($"__{kernelClass}.g.cs", StringComparison.Ordinal))
            .ToString();
    }

    // From the declaration of the launcher to the next public member
    private static string LauncherBody(string wrapper, string declaration)
    {
        var start = wrapper.IndexOf("public static unsafe void " + declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, declaration);
        var end = wrapper.IndexOf("\npublic ", start + 1, StringComparison.Ordinal);
        return end < 0 ? wrapper[start..] : wrapper[start..end];
    }
}
