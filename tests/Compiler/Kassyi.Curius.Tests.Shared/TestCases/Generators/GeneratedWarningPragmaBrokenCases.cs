using Kassyi.Curius.Core;

namespace GeneratedWarningPragmaCases;

// Pragmas whose list of codes is broken: the parser gives each broken element an identifier of no text. The user's own
// file does not compile with them, but the generated file must still keep the warnings of its header off. Each class
// has a barrier in a loop, so that the state machine of the next kernel is the place where CS0162 shows

// a string where the code goes
public static partial class DisableString
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable "CS0168"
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

// a comment where the code goes
public static partial class DisableBlockComment
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable /* everything */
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

// a header code and a string in one list
public static partial class DisableListWithString
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0162, "CS0168"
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

// empty elements after a code
public static partial class DisableEmptyElements
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning disable CS0168,,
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

// empty elements after a header code
public static partial class RestoreEmptyElements
{
    [GpuKernel]
    public static void Run(int[] o, int n)
    {
        for (int i = 0; i < n; i++)
        {
#pragma warning restore CS0162,,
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
