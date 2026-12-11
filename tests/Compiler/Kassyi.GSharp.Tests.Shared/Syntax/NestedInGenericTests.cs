#nullable enable
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Runtime;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// A struct nested in a generic type reads the type arguments of its containing types: the constructors and the members
/// of <c>Outer&lt;int&gt;.Inner</c> and <c>Outer&lt;long&gt;.Inner</c> in one kernel give the C# values on the managed path, the native CPU build and CUDA.
/// </summary>
[Category(TestCategory.Syntax)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public class NestedInGenericTests : TranspilerTestBase
{
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void InnerBoxConstructor_TwoOuterArguments_KeepEachLayout(bool forceManaged)
    {
        var r = new int[2];
        var wide = new long[1];

        Run(forceManaged, () => NestedInGenericKernels.LaunchInnerBoxConstructorKernel(r, wide));

        Assert.Equal([42, 1], r);
        Assert.Equal([1L << 40], wide);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void InnerBoxTwoArgumentConstructor_OuterArgument_StoresBoth(bool forceManaged)
    {
        var r = new int[2];

        Run(forceManaged, () => NestedInGenericKernels.LaunchInnerBoxTwoArgumentConstructorKernel(r));

        Assert.Equal([7, 3], r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedGenericConstructor_OuterAndInnerArguments_StoresBoth(bool forceManaged)
    {
        var r = new int[2];
        var wide = new long[2];

        Run(forceManaged, () => NestedInGenericKernels.LaunchNestedGenericConstructorKernel(r, wide));

        Assert.Equal([7, 9], r);
        Assert.Equal([1L << 40, 1L << 41], wide);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void InnerBoxGetter_OuterArgument_ReadsTheFields(bool forceManaged)
    {
        var r = new int[1];
        var wide = new long[1];

        Run(forceManaged, () => NestedInGenericKernels.LaunchInnerBoxGetterKernel(r, wide));

        Assert.Equal([6], r);
        Assert.Equal([1L << 40], wide);
    }

    // The managed path exists only on the CPU dialects
    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
