using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// The scenarios of <see cref="UnalignedReceiverTests"/> on the managed fallback, which runs the C# body: the third
/// path, next to the native CPU and CUDA ones, that must give the same values. The call whose callee may reach its
/// receiver through an argument runs here and on the native path as C# defines it (CUDA still faults on it).
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
[Collection(TestCollections.GlobalStateSequential)]
public class UnalignedReceiverManagedTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(UnalignedReceiverScenarios.Names), MemberType = typeof(UnalignedReceiverScenarios))]
    public void UnalignedReceiver_ManagedExecution_GivesTheCSharpValues(string scenario) =>
        UnalignedReceiverScenarios.Run(scenario, ManagedKernelRun.Run);

    // The callee bumps its receiver and reads it back through the array: C# sees 22
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MayAliasArgument_NativeAndManaged_ReadTheReceiversOwnChange()
    {
        foreach (var run in new System.Action<System.Action>[] { UnalignedReceiverScenarios.RunDirect, ManagedKernelRun.Run })
        {
            var d = UnalignedReceiverScenarios.NewOuters();
            var r = new int[1];
            run(() => UnalignedReceiverKernels.LaunchMayAliasArgumentKernel(d, r, blockDimX: 1));
            Assert.Equal(22, r[0]);
            Assert.Equal(22, d[0].Inner.X);
        }
    }

    // Each call adds 1 to X, then 10 through the argument, which is X as well: C# sees 21 + 11 and 32 + 11
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SuppressedAliasArgument_NativeAndManaged_ReadTheChangeThroughTheArgument()
    {
        foreach (var run in new System.Action<System.Action>[] { UnalignedReceiverScenarios.RunDirect, ManagedKernelRun.Run })
        {
            var d = UnalignedReceiverScenarios.NewOuters();
            var r = new int[2];
            run(() => UnalignedReceiverKernels.LaunchSuppressedAliasArgumentKernel(d, r, blockDimX: 1));
            Assert.Equal([32, 43], r);
            Assert.Equal(43, d[0].Inner.X);
        }
    }

    // The getter of a compound assignment takes the address of X, which the setter keeps: in C# it is X's own address,
    // so a read through it after X changes gives 77 (on a copy it would read memory that no longer holds the struct)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void AddressCompound_NativeAndManaged_KeepTheAddressOfTheStructItself()
    {
        // mutant: TryPlanSetter ignores MayKeepAnAddress of the getter (native)
        foreach (var run in new System.Action<System.Action>[] { UnalignedReceiverScenarios.RunDirect, ManagedKernelRun.Run })
        {
            var d = new UnalignedAddressedOuter[1];
            d[0].Inner.X = 5;
            var r = new int[1];
            // The managed path runs the kernel on d itself: the array is pinned so that the address it keeps stays valid
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(d, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                run(() => UnalignedReceiverKernels.LaunchAddressCompoundKernel(d, r, blockDimX: 1));
            }
            finally
            {
                pin.Free();
            }

            Assert.Equal(77, r[0]);
        }
    }

    // C# leaves the change made before the exception in the struct: X = 22 on the managed and the native path
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ThrowAfterChange_NativeAndManaged_KeepTheChangeMadeBeforeTheException()
    {
        // mutant: the store back runs only when the call returns (native gives 21)
        Assert.Equal(22, UnalignedReceiverScenarios.ThrowAfterChange(UnalignedReceiverScenarios.RunDirect));
        Assert.Equal(22, UnalignedReceiverScenarios.ThrowAfterChange(ManagedKernelRun.Run));
    }
}
