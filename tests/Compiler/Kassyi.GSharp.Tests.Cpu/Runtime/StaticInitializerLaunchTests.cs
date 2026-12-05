#nullable enable
using System.Linq;
using Kassyi.GSharp.Tests.Cpu.Runtime;
using Kernels = Kassyi.GSharp.Tests.Cpu.Runtime.StaticInitializerLaunchKernels;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// A launcher called from a static initializer of the kernel class runs on the native path, as it does anywhere else.
/// The path of the native library once lived in a static field of the generated part of the class, which is
/// initialized after the user's static initializers: the launcher read null there, took the managed path without
/// saying so, and the pointer launcher threw that the native library was not built.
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

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayLauncher_CalledFromAStaticInitializer_WritesTheKernelValues()
    {
        Assert.Null(Kernels.ArrayLauncherOutcome.Failure);
        Assert.Equal(s_expected, Kernels.ArrayLauncherOutcome.Values);
    }
}
