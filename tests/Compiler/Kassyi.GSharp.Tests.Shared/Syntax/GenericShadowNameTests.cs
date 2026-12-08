#nullable enable
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// Two constructions of one generic type in the signatures of a kernel class each get a native shadow struct named after
/// their type arguments, so both kernels build and give the C# values on the managed path, the native CPU build and
/// CUDA.
/// </summary>
[Category(TestCategory.Syntax)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public class GenericShadowNameTests : TranspilerTestBase
{
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoConstructions_StructParameters_KeepEachLayout(bool forceManaged)
    {
        var r = new float[2];
        var a = new ShadowBox<int> { A = 1f, V = new System.Numerics.Vector2(2f, 3f), Extra = 40 };
        var b = new ShadowBox<long> { A = 5f, V = new System.Numerics.Vector2(6f, 7f), Extra = 1L << 20 };

        Run(forceManaged, () => GenericShadowNameKernels.LaunchTwoConstructionsKernel(r, a, b));

        Assert.Equal([43f, 7f + (1 << 20)], r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void NullableArrays_TwoConstructions_KeepEachLayout(bool forceManaged)
    {
        var r = new float[2];
        ShadowBox<int>?[] xs = [new ShadowBox<int> { A = 1f, V = new System.Numerics.Vector2(2f, 3f), Extra = 40 }];
        ShadowBox<long>?[] ys = [new ShadowBox<long> { A = 5f, V = new System.Numerics.Vector2(6f, 7f), Extra = 1L << 20 }];

        Run(forceManaged, () => GenericShadowNameKernels.LaunchNullableArraysKernel(r, xs, ys));

        Assert.Equal([43f, 7f + (1 << 20)], r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedInGenericStruct_TwoConstructions_KeepEachLayout(bool forceManaged)
    {
        var r = new float[2];
        var a = new ShadowParent<int>.Inner { A = 1f, W = new System.Numerics.Vector2(2f, 3f), Extra = 40 };
        var b = new ShadowParent<long>.Inner { A = 5f, W = new System.Numerics.Vector2(6f, 7f), Extra = 1L << 20 };

        Run(forceManaged, () => GenericShadowNameKernels.LaunchNestedInGenericStructKernel(r, a, b));

        Assert.Equal([43f, 7f + (1 << 20)], r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedInGenericClass_TwoConstructions_KeepEachLayout(bool forceManaged)
    {
        var r = new float[2];
        var a = new ShadowClassOuter<int>.Cell { A = 1f, W = new System.Numerics.Vector2(2f, 3f), Extra = 40 };
        var b = new ShadowClassOuter<long>.Cell { A = 5f, W = new System.Numerics.Vector2(6f, 7f), Extra = 1L << 20 };

        Run(forceManaged, () => GenericShadowNameKernels.LaunchNestedInGenericClassKernel(r, a, b));

        Assert.Equal([43f, 7f + (1 << 20)], r);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void SwappedArguments_TwoConstructions_KeepEachLayout(bool forceManaged)
    {
        var r = new float[2];
        var a = new ShadowBox<ShadowPair<int, long>>
        {
            V = new System.Numerics.Vector2(2f, 3f),
            Extra = new ShadowPair<int, long> { First = 40, Second = 1L << 33 }
        };
        var b = new ShadowBox<ShadowPair<long, int>>
        {
            V = new System.Numerics.Vector2(6f, 7f),
            Extra = new ShadowPair<long, int> { First = 1 << 20, Second = 9 }
        };

        Run(forceManaged, () => GenericShadowNameKernels.LaunchSwappedArgumentsKernel(r, a, b));

        Assert.Equal([43f, 7f + (1 << 20)], r);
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
