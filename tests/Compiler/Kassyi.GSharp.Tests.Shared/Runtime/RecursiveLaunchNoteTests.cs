using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Runtime.Interop;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// An illegal address fault of a CUDA launch names the last kernel with recursion that was launched, since a thread
/// that ran out of its stack faults that way and the release build records nothing. These tests only build the message:
/// no kernel runs and no fault is raised.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public class RecursiveLaunchNoteTests
{
    private const CUresult IllegalAddress = CUresult.CudaErrorIllegalAddress;

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void DescribeFault_IllegalAddressAfterRecursiveLaunch_NamesTheKernelAndFunction()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(new RecursionNote("DeepKernel", "Deep at RecursionStackKernels.cu.cs(17,23)"));

        var message = RecursiveLaunchNote.DescribeFault(IllegalAddress, "CUDA Error: Illegal address");

        Assert.NotNull(message);
        Assert.Contains("DeepKernel", message, StringComparison.Ordinal);
        Assert.Contains("Deep at RecursionStackKernels.cu.cs(17,23)", message, StringComparison.Ordinal);
        Assert.Contains("CU_LIMIT_STACK_SIZE", message, StringComparison.Ordinal);
        Assert.StartsWith("CUDA Error: Illegal address", message, StringComparison.Ordinal);
        RecursiveLaunchNote.Reset();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DescribeFault_NoRecursiveLaunch_ReturnsNull()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();

        Assert.Null(RecursiveLaunchNote.DescribeFault(IllegalAddress, null));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DescribeFault_OtherFault_ReturnsNull()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(new RecursionNote("DeepKernel", "Deep at File.cu.cs(1,1)"));

        Assert.Null(RecursiveLaunchNote.DescribeFault(CUresult.CudaErrorInvalidValue, null));
        RecursiveLaunchNote.Reset();
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void DescribeFault_NoFallbackMessage_UsesTheResultName()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(new RecursionNote("DeepKernel", "Deep at File.cu.cs(1,1)"));

        var message = RecursiveLaunchNote.DescribeFault(IllegalAddress, null);

        Assert.StartsWith("CUDA Error: ", message, StringComparison.Ordinal);
        RecursiveLaunchNote.Reset();
    }

    // The note is one value of the process: the launches of the CUDA kernels of other tests set it as well
    private static void SkipOnCuda() =>
        Skip.If(AssemblyDialect.Current.IsCuda, "Launches of CUDA kernels in other tests set the note concurrently.");
}
