#nullable enable
using System.Linq;
using Kassyi.GSharp.Tests.Cpu.Runtime;
using Kernels = Kassyi.GSharp.Tests.Cpu.Runtime.StaticInitializerLaunchKernels;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// A launcher called from a static initializer of the kernel class sees what it sees anywhere else. The path of the
/// native library and the error site table once lived in static fields of the generated part of the class, which is
/// initialized after the user's static initializers: the launcher read null, took the managed path without saying
/// so, the pointer launcher threw that the native library was not built, and an error of the kernel had no source
/// location. What shows the native path is the pointer launcher, which does not run on the managed path, and the
/// location of an error, which only the native path reports.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public sealed class StaticInitializerLaunchTests
{
    private static readonly int[] s_expected = Enumerable.Range(1, Kernels.Count).ToArray();

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void PointerLauncher_CalledFromAStaticInitializer_RunsOnTheNativePath()
    {
        var outcome = Kernels.PointerLauncherOutcome;

        Assert.Null(outcome.Failure);
        Assert.Equal(s_expected, outcome.Values);
    }

    // The managed path throws the same exception with the bare message of the exception type; the member and the
    // location come from the error site table of the native path, so this also shows that the array launcher found the
    // native library and registered the table
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ArrayLauncher_FailingKernelFromAStaticInitializer_ReportsTheSourceLocation()
    {
        var failure = Kernels.ErrorSiteFailure;

        Assert.NotNull(failure);
        Assert.Contains("Index was out of range.", failure.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"in {nameof(Kernels.OutOfRangeKernel)} at StaticInitializerLaunchKernels.cu.cs",
            failure.Message,
            StringComparison.Ordinal);
        Assert.Equal(nameof(Kernels.OutOfRangeKernel), failure.Data["GSharp.MemberName"]);
        Assert.StartsWith(
            "StaticInitializerLaunchKernels.cu.cs(", failure.Data["GSharp.SourceLocation"]?.ToString(),
            StringComparison.Ordinal);
    }

    // Only that the launch completes with the values of the kernel: the managed path writes the same values, so this
    // does not tell the paths apart (the two tests above do)
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayLauncher_CalledFromAStaticInitializer_CompletesWithTheKernelValues()
    {
        Assert.Null(Kernels.ArrayLauncherOutcome.Failure);
        Assert.Equal(s_expected, Kernels.ArrayLauncherOutcome.Values);
    }
}
