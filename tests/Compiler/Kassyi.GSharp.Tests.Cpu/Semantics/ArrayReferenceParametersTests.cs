using Kassyi.GSharp.Compiler.Semantics;

namespace Kassyi.GSharp.Tests.Shared.Semantics;

/// <summary>
/// Verifies which <c>ref</c> / <c>out</c> array kernel parameters <see cref="ArrayReferenceParameters"/> passes through
/// a slot: the ones the kernel may assign, and the ones through which the kernel may see an assignment to another
/// parameter that the caller passed the same variable for.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ArrayReferenceParametersTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Semantics/ArrayReferenceParameterCases.cs")
    );

    // A nested function's parameter of the same name is another variable; the kernel's parameter stays a value
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ShadowedByLocalFunction")]
    [InlineData("ShadowedByLambda")]
    public void IsPassedByValue_NestedParameterOfTheSameNameAssigned_IsTrue(string kernel)
    {
        var data = Parameter(kernel, "data");

        Assert.True(ArrayReferenceParameters.IsPassedByValue(data));
        Assert.False(ArrayReferenceParameters.IsWritten(data));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("AssignedInLocalFunction")]
    [InlineData("SuppressedDeconstruction")]
    [InlineData("SuppressedRefArgument")]
    [InlineData("SuppressedOutArgument")]
    [InlineData("SuppressedRefLocal")]
    public void IsWritten_KernelParameterAssigned_IsTrue(string kernel)
    {
        var data = Parameter(kernel, "data");

        Assert.True(ArrayReferenceParameters.IsWritten(data));
        Assert.False(ArrayReferenceParameters.IsPassedByValue(data));
    }

    // The caller may pass one variable for both parameters, and C# then reads the assigned array through read
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ReadBesideAssigned")]
    [InlineData("ReadBesideOut")]
    public void IsWritten_ReadBesideAnAssignedParameterOfTheSameType_IsTrue(string kernel)
    {
        var read = Parameter(kernel, "read");

        Assert.True(ArrayReferenceParameters.IsWritten(read));
        Assert.False(ArrayReferenceParameters.IsPassedByValue(read));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsPassedByValue_ReadBesideAnAssignedParameterOfAnotherType_IsTrue()
    {
        Assert.True(ArrayReferenceParameters.IsPassedByValue(Parameter("ReadBesideOtherType", "read")));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsPassedByValue_TwoParametersNeitherAssigned_IsTrueForBoth()
    {
        Assert.True(ArrayReferenceParameters.IsPassedByValue(Parameter("TwoRead", "first")));
        Assert.True(ArrayReferenceParameters.IsPassedByValue(Parameter("TwoRead", "second")));
    }

    // The caller may pass a field of the ref struct for data (K(ref s, ref s.Items)); a write that cannot reach that
    // field leaves data the array it was, so data stays a value and the CUDA launch needs no slot
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("OtherFieldWritten")]
    [InlineData("SiblingStructFieldWritten")]
    public void IsPassedByValue_WriteToAnotherFieldOfARefStruct_IsTrue(string kernel)
    {
        var data = Parameter(kernel, "data");

        Assert.True(ArrayReferenceParameters.IsPassedByValue(data));
        Assert.False(ArrayReferenceParameters.IsWritten(data));
        Assert.Empty(ArrayReferenceParameters.GetStructFields(data));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("PathFieldWritten", "Items")]
    [InlineData("HolderOnPathWritten", "Second.Items")]
    [InlineData("WholeStructWritten", "Items")]
    [InlineData("MethodOfHolderCalled", "Items")]
    public void IsWritten_WriteThatMayReachTheField_IsTrue(string kernel, string path)
    {
        var data = Parameter(kernel, "data");

        Assert.True(ArrayReferenceParameters.IsWritten(data));
        Assert.False(ArrayReferenceParameters.IsPassedByValue(data));
        Assert.Contains((0, path), ArrayReferenceParameters.GetStructFields(data));
    }

    private static IParameterSymbol Parameter(string kernel, string name)
    {
        var method = s_compilation.GetTypeByMetadataName("ArrayReferences.Kernels")
            ?.GetMembers(kernel)
            .OfType<IMethodSymbol>()
            .Single();
        Assert.NotNull(method);
        return method.Parameters.Single(p => p.Name == name);
    }
}
