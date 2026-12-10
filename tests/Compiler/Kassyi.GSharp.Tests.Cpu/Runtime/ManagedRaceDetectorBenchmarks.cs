#nullable enable
using System;
using System.Diagnostics;
using Kassyi.GSharp.Runtime.Aot;
using Xunit.Abstractions;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// The cost of one access that the race detector of the managed path handles, for each shape of access, written to the
/// test output in nanoseconds. There is no pass or fail on the numbers: they explain a change of the time of a suite.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Benchmark)]
[Collection(TestCollections.DeviceExclusive)]
public class ManagedRaceDetectorBenchmarks(ITestOutputHelper output)
{
    private const int Accesses = 20_000_000;
    private const int Rounds = 5;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Access_EachShape_WritesNanosecondsPerAccess()
    {
        var rig = new RaceDetectorRig();
        // The lanes of five warps read element 9: the record keeps more witnesses than one slot holds
        for (var warp = 0; warp < 5; warp++)
        {
            rig.Read(warp * 32, 9);
        }

        rig.Read(0, 7);
        rig.Read(33, 7);
        var outside = rig.Base + (1 << 24);

        var shapes = new (string Name, Action<int> Access)[]
        {
            ("outside every range", i => rig.Probe.Read(0, outside, 4)),
            ("read, one reader", i => rig.Read(0, 5)),
            ("write, one writer", i => rig.Write(0, 6)),
            ("read, two readers", i => rig.Read(0, 7)),
            ("read, five readers", i => rig.Read(0, 9)),
            ("atomic add", i => rig.Add(0, 11))
        };

        var slowest = 0.0;
        foreach (var (name, access) in shapes)
        {
            var best = double.MaxValue;
            for (var round = 0; round < Rounds; round++)
            {
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < Accesses; i++)
                {
                    access(i);
                }

                best = Math.Min(best, watch.Elapsed.TotalMilliseconds * 1_000_000 / Accesses);
            }

            output.WriteLine($"{name}: {best:F2} ns per access (best of {Rounds} rounds of {Accesses})");
            slowest = Math.Max(slowest, best);
        }

        Assert.True(slowest > 0);
    }
}
