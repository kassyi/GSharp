#nullable enable
using System.Diagnostics;
using Kassyi.GSharp.Runtime.Interop;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// The cost of resolving the arrays a kernel assigned to many fields (<see cref="HeldArrayResolution.Resolve{T}"/>):
/// a launch with many arrays looks each field up by address, so resolving every array of a large launch stays linear.
/// A lookup that scans the launch's arrays instead gives the same answers, so only the time tells them apart.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Benchmark)]
public class HeldArrayResolutionBenchmarkTests
{
    private const int Count = 100_000;
    private const int Stride = 0x100;

    // [WHY] Linear lookups take a few milliseconds for this count; a scan per lookup visits about 5e9 entries, which
    // takes seconds. The bound leaves room for a loaded machine without letting a quadratic lookup pass
    private const int BoundMilliseconds = 1000;

    public static TheoryData<bool> Dialects() => new() { false, true };

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Dialects))]
    public void Resolve_EveryArrayOfALargeLaunchInReverse_StaysLinear(bool cuda)
    {
        var arrays = Enumerable.Range(0, Count).Select(static _ => new int[1]).ToArray();
        ILaunchArrayRegions regions;
        if (cuda)
        {
            var device = new DeviceArrayRegions();
            for (var i = 0; i < Count; i++)
            {
                device.AddShared(arrays[i], 0x10000 + (nint)i * Stride);
            }

            regions = device;
        }
        else
        {
            var host = new HostArrayRegions();
            for (var i = 0; i < Count; i++)
            {
                host.Record(arrays[i], 0x10000 + (nint)i * Stride);
            }

            regions = host;
        }

        var watch = Stopwatch.StartNew();
        var resolved = 0;
        for (var i = Count - 1; i >= 0; i--)
        {
            var found = HeldArrayResolution.Resolve(regions, new GSharpArrayProxy(0x10000 + (nint)i * Stride, 1),
                sizeof(int), arrays[0], "S.F");
            resolved += ReferenceEquals(found, arrays[i]) ? 1 : 0;
        }

        watch.Stop();
        Assert.Equal(Count, resolved);
        Assert.True(watch.ElapsedMilliseconds < BoundMilliseconds,
            $"Resolving {Count} arrays took {watch.ElapsedMilliseconds} ms");
    }
}
