using Kassyi.Curius.Core;

namespace GeneratedWarningPragmaCases;

// One class per row of the table: what a kernel body does with the warning pragmas (a disable, a restore, both) x how
// it names the code x where the body is. Each class also has a kernel after it, whose state machine is the place where
// CS0162 shows

public static partial class DisableCodePlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableCodeBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableCodeDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableCodeDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableCodeStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new DisableCodeStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableCodeStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class DisableCodeStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = DisableCodeStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct DisableCodeStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class DisableBareBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisablePaddedBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableListBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0168, CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableNoCodesBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class DisableNoCodesDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreCodePlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning restore CS0162
        if (false) { o[0] = 3; }
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreCodeBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreCodeDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning restore CS0162
        if (false) { o[0] = 3; }
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreCodeDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreCodeStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new RestoreCodeStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreCodeStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning restore CS0162
        if (false) { o[0] = 3; }
        return Value * 2;
    }
}

public static partial class RestoreCodeStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = RestoreCodeStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct RestoreCodeStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class RestoreBareBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore 162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestorePaddedBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore 0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreListBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0168, CS0162
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreNoCodesBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class RestoreNoCodesDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore
            if (false) { o[0] = 3; }
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairCodePlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
#pragma warning restore CS0162
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairCodeBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairCodeDevice
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        o[ThreadIndex.X] = Twice(o, 1);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int x)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
#pragma warning restore CS0162
        return x * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairCodeDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairCodeStructPlain
{
    [GpuKernel]
    public static void Run(int[] o)
    {
        var h = new PairCodeStructPlainHolder();
        h.Value = 1;
        o[ThreadIndex.X] = h.Twice(o);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairCodeStructPlainHolder
{
    public int Value;

    [GpuDeviceFunction]
    public int Twice(int[] o)
    {
#pragma warning disable CS0162
        if (false) { o[0] = 3; }
#pragma warning restore CS0162
        return Value * 2;
    }
}

public static partial class PairCodeStructBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = PairCodeStructBarrierHolder.Twice(o, n);
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public partial struct PairCodeStructBarrierHolder
{
    [GpuDeviceFunction]
    public static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }
}

public static partial class PairBareBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 162
            if (false) { o[0] = 3; }
#pragma warning restore 162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairPaddedBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable 0162
            if (false) { o[0] = 3; }
#pragma warning restore 0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairListBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0168, CS0162
            if (false) { o[0] = 3; }
#pragma warning restore CS0168, CS0162
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairNoCodesBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
#pragma warning restore
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: o[ThreadIndex.X] = n;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

public static partial class PairNoCodesDeviceBarrier
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        o[ThreadIndex.X] = Twice(o, n);
    }

    [GpuDeviceFunction]
    private static int Twice(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable
            if (false) { o[0] = 3; }
#pragma warning restore
            Gpu.SyncThreads();
            if (i == 3) { goto done; }
        }
        done: return n * 2;
    }

    [GpuKernel]
    public static void After(int[] o, int n)
    {
        for (int i = 0; i < n; i++) { Gpu.SyncThreads(); if (i == 3) { goto done; } }
        done: o[ThreadIndex.X] = n;
    }
}

// A code outside the five of the generated header: disabled in one body, it still warns in the next one
public static partial class NonHeaderCodeStaysScoped
{
    [GpuKernel]
    public static void First(int[] o)
    {
#pragma warning disable CS0168
        int unusedFirst;
#pragma warning restore CS0168
        o[ThreadIndex.X] = 1;
    }

    [GpuKernel]
    public static void Second(int[] o)
    {
        int unusedSecond;
        o[ThreadIndex.X] = 2;
    }
}
