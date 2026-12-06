#nullable enable
using Kassyi.GSharp.Core;
using System;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

// C# 8 constructed generic struct as an unmanaged type (pointer, stackalloc)
public struct UPair<T> where T : unmanaged
{
    public T A;
    public T B;
}

public static partial class UnmanagedConstructedTypeKernels
{
    [GpuDeviceFunction]
    public static unsafe int Dev(int v)
    {
        UPair<int> p = new UPair<int> { A = v, B = 2 };
        UPair<int>* ptr = &p;
        ptr->B += 5;
        UPair<int>* arr = stackalloc UPair<int>[2];
        arr[0] = p;
        arr[1].A = v + 1;
        arr[1].B = 3;
        return ptr->A + ptr->B * 3 + arr[0].B * 7 + arr[1].A * 11 + arr[1].B * 13;
    }

    [GpuKernel]
    public static unsafe void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        UPair<int> p = new UPair<int> { A = v, B = 2 };
        UPair<int>* ptr = &p;
        ptr->B += 5;
        UPair<int>* arr = stackalloc UPair<int>[2];
        arr[0] = p;
        arr[1].A = v + 1;
        arr[1].B = 3;
        o[t] = ptr->A + ptr->B * 3 + arr[0].B * 7 + arr[1].A * 11 + arr[1].B * 13;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 8 [Obsolete] on a property accessor of a struct used in device code
public struct ObsAcc
{
    private int _v;

    public int P
    {
        get => _v * 2;
        [Obsolete("kept for the test")]
        set => _v = value + 1;
    }

    public int Q
    {
        [Obsolete("kept for the test")]
        get => _v + 3;
        set => _v = value;
    }
}

public static partial class ObsoleteOnPropertyAccessorKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
#pragma warning disable CS0618
        ObsAcc s = default;
        s.P = v;
        int a = s.P;
        s.Q = v;
        int r = a * 5 + s.Q;
#pragma warning restore CS0618
        return r;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
#pragma warning disable CS0618
        ObsAcc s = default;
        s.P = v;
        int a = s.P;
        s.Q = v;
        o[t] = a * 5 + s.Q;
#pragma warning restore CS0618
    }
}

// C# 8 readonly struct members (method, property, accessor) incl. through an in parameter
public partial struct RoMember
{
    public int A;
    public int Count;

    [GpuDeviceFunction]
    public readonly int Twice() => A * 2;

    public readonly int Plus1 => A + 1;

    public int Q
    {
        readonly get => A + 7;
        set => A = value;
    }

    [GpuDeviceFunction]
    public void Bump()
    {
        Count++;
        A += Count;
    }
}

public static partial class ReadOnlyMembersKernels
{
    [GpuDeviceFunction]
    public static int ReadIn(in RoMember s) => s.Twice() + s.Plus1 * 3 + s.Q * 5;

    // Bump is not readonly, so a call through an in parameter works on a copy and the caller's struct is unchanged
    [GpuDeviceFunction]
    public static int Peek(in RoMember s)
    {
        s.Bump();
        return s.Count * 1000 + s.A;
    }

    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        RoMember s = new RoMember { A = v };
        s.Bump();
        s.Q = s.Q + 1;
        int peeked = Peek(in s);
        return ReadIn(in s) + s.Count + peeked;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        RoMember s = new RoMember { A = v };
        s.Bump();
        s.Q = s.Q + 1;
        int peeked = Peek(in s);
        o[t] = ReadIn(in s) + s.Count + peeked;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }

    [GpuKernel]
    public static void BarrierKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        RoMember s = new RoMember { A = v };
        s.Bump();
        Gpu.SyncThreads();
        s.Q = s.Q + 1;
        int peeked = Peek(in s);
        o[t] = ReadIn(in s) + s.Count + peeked;
    }
}

// C# 8 where T : notnull on a generic struct (closed generic use)
public struct NsBox<T> where T : notnull
{
    public T Value;
}

public static partial class NotNullConstraintStructKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        NsBox<int> b = new NsBox<int> { Value = v };
        b.Value += 3;
        return b.Value * 2;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        NsBox<int> b = new NsBox<int> { Value = v };
        b.Value += 3;
        o[t] = b.Value * 2;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}

// C# 8 nullable reference types (annotations, !, ?., ??) around arrays
public static partial class NullableRefTypesKernels
{
    public static int Dev(int v) => unchecked(v + v + v);

    [GpuDeviceFunction]
    public static int At(int[]? a, int idx) => a![idx];

    [GpuDeviceFunction]
    public static int AtOrZero(int[]? a, int idx) => a?[idx] ?? 0;

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int[]? arr = i;
        int[]? none = null;
        o[t] = arr![t] + (arr?[t] ?? 0) + (none?[t] ?? arr[t]);
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int[]? none = null;
        o[t] = At(i, t) + AtOrZero(i, t) + (AtOrZero(none, t) == 0 ? At(i, t) : 0);
    }
}

// C# 8 ??= on an array element of Nullable<int> and on a struct field
public struct NullableHolder
{
    public int? F;
}

public static partial class NullCoalesceAssignElementKernels
{
    [GpuDeviceFunction]
    public static int Dev(int v)
    {
        int?[] a = new int?[3];
        a[1] = (v & 1) == 0 ? null : v;
        a[0] ??= v;
        a[1] ??= -v;
        a[2] ??= 5;
        NullableHolder h = default;
        if ((v & 2) != 0)
        {
            h.F = v;
        }

        h.F ??= 7;
        return a[0].Value + a[1].Value * 3 + a[2].Value * 5 + h.F.Value * 7;
    }

    [GpuKernel]
    public static void InlineKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        int v = i[t];
        int?[] a = new int?[3];
        a[1] = (v & 1) == 0 ? null : v;
        a[0] ??= v;
        a[1] ??= -v;
        a[2] ??= 5;
        NullableHolder h = default;
        if ((v & 2) != 0)
        {
            h.F = v;
        }

        h.F ??= 7;
        o[t] = a[0].Value + a[1].Value * 3 + a[2].Value * 5 + h.F.Value * 7;
    }

    [GpuKernel]
    public static void DeviceKernel(int[] i, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Dev(i[t]);
    }
}
