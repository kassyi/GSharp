using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// An <c>Action</c> without type arguments as a local: the CPU dialect writes it as <c>std::function&lt;void()&gt;</c>
/// (every delegate type is written from its <c>Invoke</c> signature), and the CUDA dialect as <c>auto</c>.
/// </summary>
public static partial class ActionLocalKernels
{
    [GpuKernel]
    public static void ActionLocalKernel(int[] dst)
    {
        int t = ThreadIndex.X;
        Action f = () => dst[t] = t + 1;
        f();
    }

    [GpuKernel]
    public static void ActionMethodGroupKernel(int[] dst)
    {
        int t = ThreadIndex.X;
        Action f = Set;
        f();

        void Set() => dst[t] = t + 3;
    }

    // An Action with a type argument is std::function<void(int)>: it keeps its argument, which the one without lacks
    [GpuKernel]
    public static void ActionOfIntLocalKernel(int[] dst)
    {
        int t = ThreadIndex.X;
        Action<int> f = v => dst[t] = v + 1;
        f(t);
    }

    // The local is held across the barrier, so the CPU state machine keeps it in its frame
    [GpuKernel]
    public static void ActionAcrossBarrierKernel(int[] dst)
    {
        int t = ThreadIndex.X;
        Action f = () => dst[t] += 1;
        Gpu.SyncThreads();
        f();
    }
}
