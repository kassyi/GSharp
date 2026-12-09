#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// The race detector against a brute-force oracle. A small program of four threads (lanes 0 to 2 of warp 0 and lane 0 of
/// warp 1) is generated from a fixed seed. The oracle builds the happens-before order of the program from the rules the
/// GPU gives (program order, the block barrier, and <c>Gpu.SyncWarp</c> between the lanes that took part; a shuffle orders
/// nothing) as a transitive closure, and finds the conflicting pairs of accesses that it does not order. The detector is
/// then fed every execution of the program that keeps the meaning of the collective operations (a thread returns from a
/// collective only after all its participants arrived), one after the other.
/// </summary>
/// <remarks>
/// <para>
/// Properties: (1) the detector throws in an execution if and only if the program has a pair of conflicting accesses
/// that happens-before does not order, where two atomic operations never conflict; the order of the happens-before
/// relation does not depend on the execution, so the answer must be the same for every one. (2) When it does not throw,
/// it marks the launch as order dependent whenever the program has an unordered pair of atomic operations that need not
/// give the same result in every order (different kinds or widths, a result that is used, an atomic read and an update);
/// a mark without such a pair is allowed.
/// </para>
/// <para>
/// Coverage witnesses: <see cref="Programs_ReachEveryRuleOfTheDetector"/> counts the programs that race, that do not, that
/// have an unordered non-commutative pair, a synchronisation of lanes, a barrier, a shuffle and a pair of different widths.
/// Mutants (each shown to make the test fail): the join takes no arrival of the other lanes; the join takes an arrival of
/// an earlier epoch; a barrier starts no epoch; a plain write does not check the reads; a write does not check the
/// atomic updates; an atomic update does not mark a mixed key; a set of lanes is not replaced by a later read; the
/// accesses to part of an element are checked against the bodies of the same bytes only.
/// </para>
/// </remarks>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public class ManagedRaceDetectorOracleTests
{
    private const int Seed = 20261208;
    private const int ProgramCount = 500;
    private const int StepBudget = 8;
    private const int MaxExecutions = 2520;
    private static readonly int[] s_threadIds = [0, 1, 2, 32];

    private enum Kind
    {
        Read,
        Write,
        AtomicRead,
        Atomic,
        ReadByte,
        WriteByte,
        Read8,
        Arrive,
        Return,
        Barrier
    }

    private readonly record struct Step(Kind Kind, int Element, ManagedRaceAtomicFamily Family, bool UsesResult, int Width,
        int Instance);

    private sealed class Program
    {
        public required Step[][] Threads { get; init; }

        // The lanes that take part in each collective instance, as a mask over the threads 0 to 2
        public required int[] Participants { get; init; }

        public required bool[] IsShuffle { get; init; }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Detector_EveryExecutionOfGeneratedPrograms_AgreesWithHappensBefore()
    {
        var random = new Random(Seed);
        // The rig keeps the memory; every run of a program begins and ends its own launch
        var rig = new RaceDetectorRig();
        rig.Probe.EndLaunch();
        var failures = new List<string>();
        var executions = 0L;

        for (var index = 0; index < ProgramCount; index++)
        {
            var program = Generate(random);
            var expected = Judge(program);
            Assert.True(StepCount(program) <= StepBudget, $"program {index} has {StepCount(program)} steps");
            var executionsOfProgram = 0;
            foreach (var execution in Enumerate(program))
            {
                executions++;
                executionsOfProgram++;
                var actual = Run(rig, program, expected, execution);
                var message = Compare(expected, actual);
                if (message is not null)
                {
                    failures.Add($"program {index}: {message}\n{Describe(program)}\nexecution: {string.Join(" ", execution)}");
                    break;
                }
            }

            Assert.True(executionsOfProgram <= MaxExecutions, $"program {index} has {executionsOfProgram} executions");
            if (failures.Count > 0)
            {
                break;
            }
        }

        Assert.True(executions > ProgramCount, "the programs have too few executions");
        Assert.Empty(failures);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Programs_ReachEveryRuleOfTheDetector()
    {
        // A coverage witness for the test above: the generated programs include each of the situations its checks need
        var random = new Random(Seed);
        int racing = 0, clean = 0, marked = 0, synced = 0, barriers = 0, shuffles = 0, widths = 0, cleanWithSync = 0;
        for (var index = 0; index < ProgramCount; index++)
        {
            var program = Generate(random);
            var expected = Judge(program);
            racing += expected.Race ? 1 : 0;
            clean += expected.Race ? 0 : 1;
            marked += !expected.Race && expected.Mark ? 1 : 0;
            var hasSync = program.IsShuffle.Contains(false);
            synced += hasSync ? 1 : 0;
            cleanWithSync += hasSync && !expected.Race ? 1 : 0;
            shuffles += program.IsShuffle.Contains(true) ? 1 : 0;
            barriers += program.Threads[3].Any(static step => step.Kind == Kind.Barrier) ? 1 : 0;
            widths += program.Threads.Any(static steps => steps.Any(static step => step.Kind == Kind.Atomic && step.Width == 8))
                ? 1
                : 0;
        }

        Assert.True(racing >= 100, $"racing programs: {racing}");
        Assert.True(clean >= 100, $"clean programs: {clean}");
        Assert.True(marked >= 20, $"programs with a mark and no race: {marked}");
        Assert.True(synced >= 100, $"programs with a SyncWarp: {synced}");
        Assert.True(cleanWithSync >= 30, $"clean programs with a SyncWarp: {cleanWithSync}");
        Assert.True(barriers >= 30, $"programs with a barrier: {barriers}");
        Assert.True(shuffles >= 30, $"programs with a shuffle: {shuffles}");
        Assert.True(widths >= 30, $"programs with an atomic of eight bytes: {widths}");
    }

    private static string? Compare(Analysis expected, (bool Race, bool Mark, int First, int Second) actual)
    {
        if (expected.Race != actual.Race)
        {
            return expected.Race ? "the detector missed a race" : "the detector reported a race that is none";
        }

        // The two accesses that the report names must be a pair that nothing orders and that conflicts: a report of an
        // ordered pair, in a program that has a real race elsewhere, is a false report too
        if (actual.Race && !expected.Pairs.Contains((Math.Min(actual.First, actual.Second), Math.Max(actual.First, actual.Second))))
        {
            return $"the report names the steps {actual.First} and {actual.Second}, which are not an unordered conflicting pair";
        }

        if (!actual.Race && expected.Mark && !actual.Mark)
        {
            return "the detector did not mark a pair of atomic operations that may give another result";
        }

        return null;
    }

    private static Program Generate(Random random)
    {
        var budget = StepBudget;
        var collectives = new List<(int Participants, bool Shuffle, bool Barrier)>();
        // A collective is taken only when its steps and the two accesses that every program has still fit in the budget
        const int MinAccesses = 2;
        if (random.Next(100) < 55)
        {
            var mask = random.Next(2) == 0 ? 0b111 : (new[] { 0b011, 0b101, 0b110 })[random.Next(3)];
            if (budget - (2 * int.PopCount(mask)) >= MinAccesses)
            {
                collectives.Add((mask, false, false));
                budget -= 2 * int.PopCount(mask);
            }
        }

        if (random.Next(100) < 20 && budget - 4 >= MinAccesses)
        {
            collectives.Add((0b011, false, false));
            budget -= 4;
        }

        if (random.Next(100) < 25)
        {
            var mask = random.Next(2) == 0 ? 0b111 : 0b011;
            if (budget - (2 * int.PopCount(mask)) >= MinAccesses)
            {
                collectives.Add((mask, true, false));
                budget -= 2 * int.PopCount(mask);
            }
        }

        if (random.Next(100) < 30 && budget - 4 >= MinAccesses)
        {
            collectives.Add((0, false, true));
            budget -= 4;
        }

        // The order of the collectives is the same in every thread, so no program deadlocks
        for (var i = collectives.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (collectives[i], collectives[j]) = (collectives[j], collectives[i]);
        }

        var accesses = new List<Step>[4];
        for (var t = 0; t < 4; t++)
        {
            accesses[t] = [];
        }

        for (var left = budget; left > 0; left--)
        {
            accesses[random.Next(4)].Add(RandomAccess(random));
        }

        var participants = new int[collectives.Count];
        var shuffle = new bool[collectives.Count];
        var threads = new Step[4][];
        var units = new List<Step>[4];
        for (var t = 0; t < 4; t++)
        {
            units[t] = [];
        }

        for (var c = 0; c < collectives.Count; c++)
        {
            var (mask, isShuffle, isBarrier) = collectives[c];
            participants[c] = mask;
            shuffle[c] = isShuffle;
            for (var t = 0; t < 4; t++)
            {
                if (isBarrier)
                {
                    units[t].Add(new Step(Kind.Barrier, 0, default, false, 0, c));
                }
                else if (t < 3 && (mask & (1 << t)) != 0)
                {
                    units[t].Add(new Step(Kind.Arrive, 0, default, false, 0, c));
                    units[t].Add(new Step(Kind.Return, 0, default, false, 0, c));
                }
            }
        }

        for (var t = 0; t < 4; t++)
        {
            // The accesses go anywhere between the collective units, which keep their order and stay in pairs
            var sequence = new List<Step>();
            var unitIndex = 0;
            var pending = new List<Step>(accesses[t]);
            var total = pending.Count + units[t].Count;
            for (var slot = 0; slot < total; slot++)
            {
                var unitsLeft = units[t].Count - unitIndex;
                var takeUnit = unitsLeft > 0 && (pending.Count == 0 || random.Next(pending.Count + unitsLeft) >= pending.Count);
                if (takeUnit)
                {
                    var first = units[t][unitIndex++];
                    sequence.Add(first);
                    if (first.Kind == Kind.Arrive)
                    {
                        sequence.Add(units[t][unitIndex++]);
                        slot++;
                    }
                }
                else
                {
                    var pick = random.Next(pending.Count);
                    sequence.Add(pending[pick]);
                    pending.RemoveAt(pick);
                }
            }

            threads[t] = [.. sequence];
        }

        return new Program { Threads = threads, Participants = participants, IsShuffle = shuffle };
    }

    private static Step RandomAccess(Random random)
    {
        var roll = random.Next(100);
        var element = random.Next(2);
        if (roll < 20)
        {
            return new Step(Kind.Read, element, default, false, 4, 0);
        }

        if (roll < 40)
        {
            return new Step(Kind.Write, element, default, false, 4, 0);
        }

        if (roll < 50)
        {
            return new Step(Kind.AtomicRead, element, default, true, 4, 0);
        }

        if (roll < 78)
        {
            var family = random.Next(4) == 0 ? ManagedRaceAtomicFamily.And : ManagedRaceAtomicFamily.Add;
            var wide = random.Next(5) == 0;

            // An atomic operation of eight bytes sits at an aligned address: it covers both elements
            return new Step(Kind.Atomic, wide ? 0 : element, family, random.Next(4) == 0, wide ? 8 : 4, 0);
        }

        if (roll < 86)
        {
            return new Step(Kind.ReadByte, 0, default, false, 1, 0);
        }

        if (roll < 94)
        {
            return new Step(Kind.WriteByte, 0, default, false, 1, 0);
        }

        return new Step(Kind.Read8, 0, default, false, 8, 0);
    }

    private static (int Low, int High) Bytes(Step step) => step.Kind switch
    {
        Kind.ReadByte or Kind.WriteByte => (1, 2),
        Kind.Read8 => (0, 8),
        Kind.Atomic => (4 * step.Element, (4 * step.Element) + step.Width),
        _ => (4 * step.Element, (4 * step.Element) + 4)
    };

    private static bool IsAccess(Step step) => step.Kind <= Kind.Read8;

    private static bool IsWrite(Step step) => step.Kind is Kind.Write or Kind.WriteByte or Kind.Atomic;

    private static bool IsAtomic(Step step) => step.Kind is Kind.AtomicRead or Kind.Atomic;

    private static int StepCount(Program program) => program.Threads.Sum(static steps => steps.Length);

    // What the oracle knows of a program: whether it has a pair of conflicting accesses that happens-before does not order
    // (and which pairs, by the number of the step), and whether it has an unordered pair of atomic operations that need
    // not give the same result in every order
    private sealed class Analysis
    {
        public bool Race { get; set; }

        public bool Mark { get; set; }

        public HashSet<(int, int)> Pairs { get; } = [];

        public int[][] NodeOf { get; set; } = [];
    }

    private static Analysis Judge(Program program)
    {
        var nodes = new List<(int Thread, int Index)>();
        var node = new int[4][];
        for (var t = 0; t < 4; t++)
        {
            node[t] = new int[program.Threads[t].Length];
            for (var k = 0; k < node[t].Length; k++)
            {
                node[t][k] = nodes.Count;
                nodes.Add((t, k));
            }
        }

        var analysis = new Analysis { NodeOf = node };

        var n = nodes.Count;
        var reach = new bool[n, n];
        for (var t = 0; t < 4; t++)
        {
            for (var k = 0; k + 1 < node[t].Length; k++)
            {
                reach[node[t][k], node[t][k + 1]] = true;
            }
        }

        for (var c = 0; c < program.Participants.Length; c++)
        {
            var arrives = new List<int>();
            var returns = new List<int>();
            for (var t = 0; t < 4; t++)
            {
                for (var k = 0; k < node[t].Length; k++)
                {
                    var step = program.Threads[t][k];
                    if (step.Instance != c)
                    {
                        continue;
                    }

                    if (step.Kind == Kind.Barrier)
                    {
                        arrives.Add(node[t][k]);
                        returns.Add(node[t][k]);
                    }
                    else if (step.Kind == Kind.Arrive && !program.IsShuffle[c])
                    {
                        arrives.Add(node[t][k]);
                    }
                    else if (step.Kind == Kind.Return && !program.IsShuffle[c])
                    {
                        returns.Add(node[t][k]);
                    }
                }
            }

            // Everything a participant did before it arrived is ordered before what every participant does after it returned
            foreach (var from in arrives)
            {
                foreach (var to in returns)
                {
                    reach[from, to] = true;
                }
            }
        }

        for (var k = 0; k < n; k++)
        {
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    reach[i, j] |= reach[i, k] && reach[k, j];
                }
            }
        }

        for (var a = 0; a < n; a++)
        {
            var first = program.Threads[nodes[a].Thread][nodes[a].Index];
            for (var b = a + 1; b < n; b++)
            {
                var second = program.Threads[nodes[b].Thread][nodes[b].Index];
                if (nodes[a].Thread == nodes[b].Thread || !IsAccess(first) || !IsAccess(second) || reach[a, b] || reach[b, a])
                {
                    continue;
                }

                var (lowA, highA) = Bytes(first);
                var (lowB, highB) = Bytes(second);
                if (lowA >= highB || lowB >= highA)
                {
                    continue;
                }

                var bothAtomic = IsAtomic(first) && IsAtomic(second);
                if (!bothAtomic && (IsWrite(first) || IsWrite(second)))
                {
                    analysis.Race = true;
                    analysis.Pairs.Add((a, b));
                }

                if (bothAtomic && (first.Kind == Kind.Atomic || second.Kind == Kind.Atomic) && !Commute(first, second))
                {
                    analysis.Mark = true;
                }
            }
        }

        return analysis;
    }

    private static bool Commute(Step first, Step second) =>
        first.Kind == Kind.Atomic && second.Kind == Kind.Atomic && first.Family == second.Family
        && first.Width == second.Width && !first.UsesResult && !second.UsesResult;

    // Every order of the steps of the threads in which a collective operation returns only after all its participants
    // arrived and the block barrier is passed by all four threads together
    private static IEnumerable<List<(int Thread, int Index)>> Enumerate(Program program)
    {
        var position = new int[4];
        var arrived = new int[program.Participants.Length];
        var events = new List<(int Thread, int Index)>();
        return Walk(program, position, arrived, events);
    }

    private static IEnumerable<List<(int Thread, int Index)>> Walk(Program program, int[] position, int[] arrived,
        List<(int Thread, int Index)> events)
    {
        var finished = true;
        for (var t = 0; t < 4; t++)
        {
            finished &= position[t] == program.Threads[t].Length;
        }

        if (finished)
        {
            yield return [.. events];
            yield break;
        }

        var atBarrier = true;
        for (var t = 0; t < 4; t++)
        {
            atBarrier &= position[t] < program.Threads[t].Length && program.Threads[t][position[t]].Kind == Kind.Barrier;
        }

        if (atBarrier)
        {
            for (var t = 0; t < 4; t++)
            {
                events.Add((t, position[t]));
                position[t]++;
            }

            foreach (var execution in Walk(program, position, arrived, events))
            {
                yield return execution;
            }

            for (var t = 3; t >= 0; t--)
            {
                position[t]--;
                events.RemoveAt(events.Count - 1);
            }
        }

        for (var t = 0; t < 4; t++)
        {
            if (position[t] == program.Threads[t].Length)
            {
                continue;
            }

            var step = program.Threads[t][position[t]];
            if (step.Kind == Kind.Barrier)
            {
                continue;
            }

            if (step.Kind == Kind.Return && arrived[step.Instance] != program.Participants[step.Instance])
            {
                continue;
            }

            if (step.Kind == Kind.Arrive)
            {
                arrived[step.Instance] |= 1 << t;
            }

            events.Add((t, position[t]));
            position[t]++;
            foreach (var execution in Walk(program, position, arrived, events))
            {
                yield return execution;
            }

            position[t]--;
            events.RemoveAt(events.Count - 1);
            if (step.Kind == Kind.Arrive)
            {
                arrived[step.Instance] &= ~(1 << t);
            }
        }
    }

    private static (bool Race, bool Mark, int First, int Second) Run(RaceDetectorRig rig, Program program, Analysis analysis,
        List<(int Thread, int Index)> execution)
    {
        var probe = rig.Probe;
        probe.BeginLaunch(new ManagedRaceRange(rig.Base, RaceDetectorRig.Elements * sizeof(int), sizeof(int), "a"));
        probe.BeginBlock();

        // The site of an access is the number of its step plus one, so that a report names the pair it is about
        var asked = new List<int>();
        probe.SetSiteResolver(site =>
        {
            asked.Add(site);
            return new ManagedRaceSite("oracle", site, 1, "step", ManagedRaceAccessKind.Read);
        });
        var barrierSeen = new HashSet<int>();
        try
        {
            foreach (var (thread, index) in execution)
            {
                var step = program.Threads[thread][index];
                var tid = s_threadIds[thread];
                var site = analysis.NodeOf[thread][index] + 1;
                switch (step.Kind)
                {
                    case Kind.Read:
                        probe.Read(tid, rig.At(step.Element), 4, site);
                        break;
                    case Kind.Write:
                        probe.Write(tid, rig.At(step.Element), 4, site);
                        break;
                    case Kind.AtomicRead:
                        probe.AtomicRead(tid, rig.At(step.Element), 4, site);
                        break;
                    case Kind.Atomic:
                        probe.Atomic(tid, rig.At(step.Element), step.Width, step.Family, 1, 0, step.UsesResult, site);
                        break;
                    case Kind.ReadByte:
                        probe.Read(tid, rig.Base + 1, 1, site);
                        break;
                    case Kind.WriteByte:
                        probe.Write(tid, rig.Base + 1, 1, site);
                        break;
                    case Kind.Read8:
                        probe.Read(tid, rig.Base, 8, site);
                        break;
                    case Kind.Arrive when !program.IsShuffle[step.Instance]:
                        probe.Arrive(tid, Slot(step.Instance, tid));
                        break;
                    case Kind.Return when !program.IsShuffle[step.Instance]:
                        probe.Join(tid, Slots(program, step.Instance));
                        break;
                    case Kind.Barrier when barrierSeen.Add(step.Instance):
                        probe.Barrier();
                        break;
                }
            }
        }
        catch (GpuDataRaceException)
        {
            // A site of 0 is no site: a report that cannot name an access of the program fails the pair check
            var reported = asked.Select(static site => site - 1).Distinct().ToArray();
            return (true, probe.OrderDependent, reported.Length > 0 ? reported[0] : -1, reported.Length > 1 ? reported[1] : -1);
        }
        finally
        {
            probe.EndLaunch();
        }

        return (false, probe.OrderDependent, -1, -1);
    }

    private static int Slot(int instance, int tid) => (instance * 64) + tid;

    private static int[] Slots(Program program, int instance) =>
    [
        .. Enumerable.Range(0, 3).Where(t => (program.Participants[instance] & (1 << t)) != 0).Select(t => Slot(instance, t))
    ];

    private static string Describe(Program program)
    {
        var lines = new List<string>();
        for (var t = 0; t < 4; t++)
        {
            lines.Add($"  thread {s_threadIds[t]}: " + string.Join("; ", program.Threads[t].Select(Show)));
        }

        lines.Add("  collectives: " + string.Join(", ", program.Participants.Select(
            (mask, i) => $"#{i} mask {Convert.ToString(mask, 2)}{(program.IsShuffle[i] ? " shuffle" : string.Empty)}")));
        return string.Join("\n", lines);
    }

    private static string Show(Step step) => step.Kind switch
    {
        Kind.Atomic => $"{step.Family}{(step.UsesResult ? "+result" : string.Empty)}[{step.Element}]x{step.Width}",
        Kind.Arrive or Kind.Return or Kind.Barrier => $"{step.Kind}#{step.Instance}",
        _ => $"{step.Kind}[{step.Element}]"
    };
}
