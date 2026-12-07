#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>A struct argument that holds an array, for <see cref="ManagedRaceRangeKernels"/>.</summary>
public struct RaceRangeHolder
{
    public int[] Data;
    public int Offset;
}

/// <summary>Kernels whose arguments of each kind are registered with the race detector when the grid starts.</summary>
[SkipSnapshotConsistency("Run by ManagedRaceRangeTests, which checks the ranges the managed path registers")]
public static partial class ManagedRaceRangeKernels
{
    // Every kind of argument that has memory: an array, a span, a reference, an array held by a struct, and the output
    [GpuKernel]
    public static void SumArgumentsKernel(int[] a, Span<int> s, ref int total, RaceRangeHolder h, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = a[t];
        Gpu.SyncThreads();
        output[t] += s[t] + total + h.Data[t] + h.Offset;
    }

    // Only a scalar and the output
    [GpuKernel]
    public static void ScalarKernel(int n, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = n + t;
        Gpu.SyncThreads();
        output[t] += 1;
    }

    // Blocks that meet at a grid barrier run in phases, which another launch path starts
    [GpuKernel(Cooperative = true)]
    public static void CooperativeKernel(int[] input, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = input[t] + 1;
        Gpu.SyncGrid();
        output[t] += 1;
    }
}
