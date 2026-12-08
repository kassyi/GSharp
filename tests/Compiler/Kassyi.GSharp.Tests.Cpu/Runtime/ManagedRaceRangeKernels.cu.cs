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

    // A kernel that returns a value has an automatic result next to its arguments
    [GpuKernel]
    public static int ReturningKernel(int[] a, Span<int> s)
    {
        int t = ThreadIndex.X;
        Gpu.SyncThreads();
        return a[t] + s[t];
    }

    // The array of a ref parameter is registered like the array of a value parameter
    [GpuKernel]
    public static void RefArrayKernel(ref int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = a[t];
        Gpu.SyncThreads();
        output[t] += 1;
    }

    // An array argument that is null: the launch must not look at it unless the kernel does
    [GpuKernel]
    public static void NullArrayUnusedKernel(int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = t;
        Gpu.SyncThreads();
        output[t] += 1;
    }

    [GpuKernel]
    public static void NullArrayReadKernel(int[] a, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = a[t];
        Gpu.SyncThreads();
        output[t] += 1;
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

    // The same kernel with no barrier and with two: how many epochs the managed path starts depends on the barriers
    [GpuKernel]
    public static void NoBarrierKernel(int n, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = n + t;
    }

    [GpuKernel]
    public static void TwoBarrierKernel(int n, int[] output)
    {
        int t = ThreadIndex.X;
        output[t] = n + t;
        Gpu.SyncThreads();
        output[t] += 1;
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
