#nullable enable
using Kassyi.GSharp.Tests.Shared.Differential;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// Runs the native build of the device functions of <see cref="IrNullSpellingKernels"/>. A build that asks for the IR
/// route writes them from the IR, which spells each null by its type; the values are the same as C# gives.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class IrNullSpellingTests
{
    private static readonly string s_dllPath = DiffPaths.NativeLibraryPath(typeof(IrNullSpellingTests).Assembly);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void NullSpellingKernel_NativeRun_SeesEveryNullAsNull()
    {
        DiffPaths.EnsureNativeLibrary(s_dllPath);
        var flags = new int[7];

        IrNullSpellingKernels.LaunchNullSpellingKernel(flags, blockDimX: 1);

        // The two nullables have no value, the delegates and the arrays are null, and the kernel ran to its end
        Assert.Equal([0, 0, 1, 1, 1, 1, 1], flags);
    }
}
