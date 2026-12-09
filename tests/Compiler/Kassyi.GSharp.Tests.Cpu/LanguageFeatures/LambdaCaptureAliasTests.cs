#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Cpu.LanguageFeatures;

/// <summary>
/// A lambda that is kept after the scope of a variable it captures reads the variable C# keeps for it, also when a ref
/// local wrote the variable before the lambda was made, a local function is used above its declaration, or the delegate
/// is kept in a local outside the loop and called while the variable is alive. The expected values come from the same
/// C# run on the host. The forms that a write after the lambda would make wrong are GSH0127
/// (LambdaCaptureDiagnosticsTests).
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class LambdaCaptureAliasTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RefLocalCapture_RefLocalWrittenBeforeLambda_ReadsTheWrittenValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureAliasKernels.RefLocalWrittenBeforeLambda);

        Run(managed,
            () => LambdaCaptureAliasKernels.LaunchRefLocalWrittenBeforeLambdaKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: the ref local wrote 100 + t before the lambda was
        // made
        Assert.Equal(100, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RefFieldCapture_RefToFieldWrittenBeforeLambda_ReadsTheWrittenValue(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureAliasKernels.RefFieldWrittenBeforeLambda);

        Run(managed,
            () => LambdaCaptureAliasKernels.LaunchRefFieldWrittenBeforeLambdaKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: the ref to the field wrote 200 + t before the
        // lambda was made
        Assert.Equal(200, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalFunctionCapture_UsedAboveDeclarationAndNotWrittenAfter_ReadsTheValueOfItsIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureAliasKernels.LocalFunctionConvertedBeforeDeclaration);

        Run(managed,
            () => LambdaCaptureAliasKernels.LaunchLocalFunctionConvertedBeforeDeclarationKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: the second iteration: 10 + 0 + 1 + 100
        Assert.Equal(111, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalFunctionCapture_CalledAboveDeclarationAndNotWrittenAfter_ReadsTheValueOfItsIteration(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureAliasKernels.LocalFunctionCalledBeforeDeclaration);

        Run(managed,
            () => LambdaCaptureAliasKernels.LaunchLocalFunctionCalledBeforeDeclarationKernel(
                output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: the second iteration: 10 + 0 + 1 + 100
        Assert.Equal(111, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void HolderOutsideLoop_CalledAfterStoreInIteration_SeesTheWriteAfterTheLambda(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureAliasKernels.HolderOutsideCalledInIteration);

        Run(managed,
            () => LambdaCaptureAliasKernels.LaunchHolderOutsideCalledInIterationKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: (0 + 1) + (1 + 1) + (2 + 1)
        Assert.Equal(6, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void HolderOutsideLoop_CalledInInnerLoopOfIteration_SeesEveryWrite(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaCaptureAliasKernels.HolderOutsideCalledInInnerLoop);

        Run(managed,
            () => LambdaCaptureAliasKernels.LaunchHolderOutsideCalledInInnerLoopKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // Thread 0, so that the host values are not the only oracle: (1 + 2) + (2 + 3) + (3 + 4)
        Assert.Equal(15, output[0]);
    }

    private static int[] HostValues(Func<int, int> function)
    {
        var values = new int[ThreadCount];
        for (int t = 0; t < values.Length; t++)
        {
            values[t] = function(t);
        }

        return values;
    }
}
