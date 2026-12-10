using Kassyi.GSharp.Core;

namespace IrCppCases;

public static partial class IrCppStackKernels
{
    [GpuKernel] public static void StackBarrierOnly(int n) { Gpu.SyncThreads(); }
    [GpuDeviceFunction] public static void StackBarrierOnlyTwin(int n) { }

    [GpuKernel] public static void StackBarrierBetween(int n) { int x = 3; Gpu.SyncThreads(); int y = x; }
    [GpuDeviceFunction] public static void StackBarrierBetweenTwin(int n) { int x = 3; int y = x; }

    [GpuKernel] public static void StackBarrierInLoop(bool flag) { while (flag) { int a = 1; Gpu.SyncThreads(); int b = a; } }
    [GpuDeviceFunction] public static void StackBarrierInLoopTwin(bool flag) { while (flag) { int a = 1; int b = a; } }

    [GpuKernel] public static void StackBarrierInIf(bool flag) { int v = 1; if (flag) { int a = v; Gpu.SyncThreads(); int b = a; } int w = v; }
    [GpuDeviceFunction] public static void StackBarrierInIfTwin(bool flag) { int v = 1; if (flag) { int a = v; int b = a; } int w = v; }

    [GpuKernel] public static void StackBarrierInElse(bool flag) { if (flag) { return; } else { Gpu.SyncThreads(); } }
    [GpuDeviceFunction] public static void StackBarrierInElseTwin(bool flag) { if (flag) { return; } else { } }

    [GpuKernel] public static void StackBarrierTwice(bool flag) { Gpu.SyncThreads(); while (flag) { Gpu.SyncThreads(); } }
    [GpuDeviceFunction] public static void StackBarrierTwiceTwin(bool flag) { while (flag) { } }

    [GpuKernel] public static void StackEarlyReturn(bool flag, int n) { if (flag) return; Gpu.SyncThreads(); int y = n; }
    [GpuDeviceFunction] public static void StackEarlyReturnTwin(bool flag, int n) { if (flag) return; int y = n; }

    [GpuKernel] public static int StackResult(bool flag) { Gpu.SyncThreads(); return 7; }

    [GpuKernel] public static void StackBarrierArithmetic(int n) { int x = n + 1; Gpu.SyncThreads(); int y = x * 2; }
    [GpuDeviceFunction] public static void StackBarrierArithmeticTwin(int n) { int x = n + 1; int y = x * 2; }

    [GpuKernel] public static void StackBarrierRemainder(int n, int m) { int r = n % m; Gpu.SyncThreads(); int q = n / m; }
    [GpuDeviceFunction] public static void StackBarrierRemainderTwin(int n, int m) { int r = n % m; int q = n / m; }

    [GpuKernel] public static void StackBarrierCompare(int n) { if (n > 0) { Gpu.SyncThreads(); } }
    [GpuDeviceFunction] public static void StackBarrierCompareTwin(int n) { if (n > 0) { } }

    [GpuKernel] public static int StackResultExpression(int n) { Gpu.SyncThreads(); return n + 1; }
    [GpuKernel] public static int StackResultInBranch(bool flag) { Gpu.SyncThreads(); if (flag) return 1; return 2; }

    [GpuKernel] public static void StackNoBarrier(int n) { int x = n; }
    [GpuKernel] public static void StackBarrierInCallee(int n) { StackCallee(n); }
    [GpuDeviceFunction] public static void StackCallee(int n) { Gpu.SyncThreads(); }
    [GpuKernel] public static void StackBarrierThenSuspendingCall(int n) { Gpu.SyncThreads(); StackCalleeNoArguments(); }
    [GpuDeviceFunction] public static void StackCalleeNoArguments() { Gpu.SyncThreads(); }
    [GpuKernel] public static void StackBarrierThenShuffle(int n) { Gpu.SyncThreads(); int v = Warp.ShuffleXorSync(0xFFFFFFFFu, n, 1); }
    [GpuKernel] public static void StackShuffleOnly(int n) { int v = Warp.ShuffleXorSync(0xFFFFFFFFu, n, 1); }
    [GpuKernel] public static void StackBarrierActiveMask(int n) { Gpu.SyncThreads(); var m = Warp.ActiveMask(); }
    [GpuKernel] public static void StackBarrierExpressionBody(int n) => Gpu.SyncThreads();
    [GpuKernel] public static void StackBarrierByAddress(in int n, int[] data) { Gpu.SyncThreads(); data[0] = n; }
}
