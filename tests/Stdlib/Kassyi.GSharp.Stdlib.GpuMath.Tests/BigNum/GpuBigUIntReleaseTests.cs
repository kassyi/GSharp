#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The release of a group of device numbers after a failed allocation or at the end of a launch: every release is
/// attempted, and the failures are reported without hiding the original exception.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class GpuBigUIntReleaseTests
{
    // A number that records its release in the log and throws when it was made to
    private readonly record struct Recording(List<string> Log, string Name, bool Throws) : IDisposable
    {
        public void Dispose()
        {
            Log.Add(Name);
            if (Throws)
            {
                throw new InvalidOperationException($"release of {Name}");
            }
        }
    }

    // One release that throws does not stop the ones after it, a missing number is skipped, and the failure is kept.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/GpuBigUIntRelease.cs:Release
    //         `(errors ??= []).Add(ex);` -> `throw;` (the releases after the failed one never run)
    // mutant: GpuBigUIntRelease.cs:ReleaseIfAllocated `if (number is { } allocated)` ->
    //         `if (number is null)` (an allocated number stays allocated)
    // input: four slots, the second throws and the third was never allocated
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Release_OneReleaseThrows_ReleasesTheOthersAndKeepsTheFailure()
    {
        var log = new List<string>();
        List<Exception>? errors = null;

        GpuBigUIntRelease.Release(new Recording(log, "a", false), ref errors);
        GpuBigUIntRelease.Release(new Recording(log, "b", true), ref errors);
        GpuBigUIntRelease.ReleaseIfAllocated<Recording>(null, ref errors);
        GpuBigUIntRelease.ReleaseIfAllocated<Recording>(new Recording(log, "d", false), ref errors);

        Assert.Equal(["a", "b", "d"], log);
        var error = Assert.Single(errors ?? []);
        Assert.Equal("release of b", error.Message);
    }

    // Two failures are both kept, in the order they happened.
    // mutant: GpuBigUIntRelease.cs:Release `(errors ??= []).Add(ex);` -> `errors = [ex];`
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Release_TwoReleasesThrow_KeepsBothInOrder()
    {
        var log = new List<string>();
        List<Exception>? errors = null;

        GpuBigUIntRelease.Release(new Recording(log, "a", true), ref errors);
        GpuBigUIntRelease.Release(new Recording(log, "b", true), ref errors);

        Assert.Equal(["release of a", "release of b"], (errors ?? []).Select(static e => e.Message));
    }

    // No failure leaves the list null, so the caller has nothing to throw.
    // mutant: GpuBigUIntRelease.cs:Release `number.Dispose();` -> `errors ??= []; number.Dispose();`
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Release_EveryReleaseSucceeds_LeavesTheErrorsNull()
    {
        var log = new List<string>();
        List<Exception>? errors = null;

        GpuBigUIntRelease.Release(new Recording(log, "a", false), ref errors);
        GpuBigUIntRelease.ReleaseIfAllocated<Recording>(new Recording(log, "b", false), ref errors);

        Assert.Null(errors);
        Assert.Equal(["a", "b"], log);
    }

    // After a failed allocation the original exception comes first in the aggregate, the release failures after it;
    // with no release failure nothing is thrown, so that the caller's `throw;` keeps the original as it is.
    // mutant: GpuBigUIntRelease.cs:ThrowIfReleaseFailed `releaseErrors.Insert(0, original);` ->
    //         `releaseErrors.Add(original);`
    // mutant: GpuBigUIntRelease.cs:ThrowIfReleaseFailed `if (releaseErrors is null)` ->
    //         `if (releaseErrors is not null)`
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ThrowIfReleaseFailed_ReleaseFailed_PutsTheOriginalFirst()
    {
        var original = new OutOfMemoryException("rent");
        var release = new InvalidOperationException("release");

        GpuBigUIntRelease.ThrowIfReleaseFailed(original, null);
        var aggregate = Assert.Throws<AggregateException>(
            () => GpuBigUIntRelease.ThrowIfReleaseFailed(original, [release]));

        Assert.Equal([original, release], aggregate.InnerExceptions);
    }

    // At the end of a launch one failure is rethrown as it is and several together.
    // mutant: GpuBigUIntRelease.cs:ThrowReleaseErrors `releaseErrors.Count == 1` -> `releaseErrors.Count == 0`
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ThrowReleaseErrors_ZeroOneAndTwoFailures_ThrowsNothingTheFailureOrBoth()
    {
        var first = new InvalidOperationException("first");
        var second = new InvalidOperationException("second");

        GpuBigUIntRelease.ThrowReleaseErrors(null);
        Assert.Same(first, Assert.Throws<InvalidOperationException>(
            () => GpuBigUIntRelease.ThrowReleaseErrors([first])));
        var both = Assert.Throws<AggregateException>(() => GpuBigUIntRelease.ThrowReleaseErrors([first, second]));
        Assert.Equal([first, second], both.InnerExceptions);
    }
}
