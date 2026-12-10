using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// A member called on a struct at an unaligned offset is called on a copy, and only the bytes the call changed are
/// stored back: a field of the same struct that another thread writes during the call keeps that thread's value, as in
/// C#, where the two threads write different fields. The member waits inside the call, so the other thread's write
/// lands between the copy and the store back.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
[Collection(TestCollections.DeviceExclusive)]
public class UnalignedReceiverRaceTests
{
    // Clock cycles: far more than the copy takes, far less than the 4,000,000 the member waits
    private const long Margin = 100_000;

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 0, 22)] // SlowBump, Y by a field store
    [InlineData(0, 1, 22)] // SlowBump, Y by another call
    [InlineData(1, 0, 10)] // SlowScaled = 30
    [InlineData(1, 1, 10)]
    [InlineData(2, 0, 22)] // SlowCounted
    [InlineData(2, 1, 22)]
    public void SiblingWriteDuringCall_AnotherThreadWritesY_BothWritesStay(int call, int form, int expectedX)
    {
        // mutant: the store back assigns the whole copy (Y returns to 7)
        var d = new[] { new RaceOuter { A = 0xA0, Inner = new RaceInner { X = 21, Y = 7 } } };
        var r = new int[1];
        var t = new long[3];

        UnalignedReceiverRaceKernels.LaunchSiblingWriteDuringCallKernel(d, r, t, call, form, blockDimX: 64);

        // The write landed well after the copy was taken and well before it was stored back; otherwise the run proves
        // nothing about the store back (a whole-struct store back passes when the write comes first or last)
        Assert.InRange(t[2], t[0] + Margin, t[1] - Margin);
        Assert.Equal((0xA0, expectedX, 5), (d[0].A, d[0].Inner.X, d[0].Inner.Y));
        Assert.Equal(call == 2 ? 22 : 0, r[0]);
    }
}
