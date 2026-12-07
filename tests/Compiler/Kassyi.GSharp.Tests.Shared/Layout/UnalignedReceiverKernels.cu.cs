using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Layout;

// A 4-byte aligned struct whose members are called on it while it lies at an offset that its alignment does not divide
public partial struct UnalignedInner
{
    public int X;
    public int Y;

    // A getter that writes nothing: a const member function
    public int Twice => X * 2;

    public int Scaled
    {
        get => X * 3;
        set => X = value / 3;
    }

    // Scaled with a readonly getter: a compound assignment still stores back what the setter changes
    public int Tripled
    {
        readonly get => X * 3;
        set => X = value / 3;
    }

    // A getter that changes its receiver
    public int Counted
    {
        get
        {
            Y += 1;
            return X;
        }
    }

    public UnalignedPair Pair => new UnalignedPair { A = X, B = Y };

    // A getter that changes Y and a setter that writes Y again: a compound assignment stores the getter's change first,
    // and must not store it again after the setter's
    public int Mirrored
    {
        get
        {
            Y += 1;
            return X;
        }
        set
        {
            Y = value;
            X = value;
        }
    }

    [GpuDeviceFunction]
    public void Bump()
    {
        X += 1;
    }

    [GpuDeviceFunction]
    public int Plus(int k) => X + k;

    [GpuDeviceFunction]
    public int BumpGet()
    {
        X += 1;
        return X;
    }

    [GpuDeviceFunction]
    public readonly int ReadSum() => X + Y;

    // Changes the struct, then fails when k is 0
    [GpuDeviceFunction]
    public int BumpThenDivide(int k)
    {
        X += 1;
        return X / k;
    }

    // An in parameter that reaches a local of the caller, never the receiver's array
    [GpuDeviceFunction]
    public void Absorb(in UnalignedInner other)
    {
        X += other.X;
    }

    // An array, which reaches the receiver only when the receiver is not a local
    [GpuDeviceFunction]
    public int AddFirst(int[] values)
    {
        X += values[0];
        return X;
    }

    // An array that may hold the receiver itself: C# sees the receiver's own change through it
    [GpuDeviceFunction]
    public int BumpAndReadThrough(UnalignedOuter[] data)
    {
        X += 1;
        return data[0].Inner.X;
    }
}

public struct UnalignedPair
{
    public int A;
    public int B;

    public int Sum => A + B;
}

// UnalignedInner at offset 1
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public partial struct UnalignedOuter
{
    public byte A;
    public UnalignedInner Inner;

    // Calls on its own unaligned member, by the bare name and through this
    [GpuDeviceFunction]
    public void BumpOwn()
    {
        Inner.Bump();
        this.Inner.Bump();
    }

    public int OwnTwice => Inner.Twice;
}

// A struct with a const member on the device ([GpuReadOnly]): it has no default constructor in C++
public partial struct UnalignedConstInner
{
    [GpuReadOnly] public int Step;
    public int X;

    [GpuDeviceFunction]
    public void Bump()
    {
        X += Step;
    }

    public readonly int Next => X + Step;
}

// UnalignedConstInner at offset 1
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct UnalignedConstOuter
{
    public byte A;
    public UnalignedConstInner Inner;
}

// A packed struct inside a packed struct: UnalignedInner at offset 1 of UnalignedMiddle, which is at offset 1
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct UnalignedMiddle
{
    public byte B;
    public UnalignedInner Inner;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct UnalignedNested
{
    public byte A;
    public UnalignedMiddle Middle;
}

// An aligned struct whose member is aligned in it, at offset 1 of a packed struct: the member is unaligned as a whole
public struct UnalignedHolder
{
    public int K;
    public UnalignedInner Inner;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct UnalignedDeep
{
    public byte A;
    public UnalignedHolder Holder;
}

// A property whose getter takes the address of X and whose setter keeps the value it is given: a compound assignment
// keeps the address of X itself in C#, and of a copy that no longer exists if the getter ran on one
public partial struct UnalignedAddressed
{
    public int X;
    public long Saved;

    public unsafe long Address
    {
        // Writes Saved so that the getter is not a const member function, where &X would be a const int*
        get
        {
            Saved = 0;
            fixed (int* address = &X)
            {
                return (long)address;
            }
        }
        set => Saved = value;
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct UnalignedAddressedOuter
{
    public byte A;
    public UnalignedAddressed Inner;
}

// A struct with 3 bytes of padding after B: a call on a copy must leave them as they were
public partial struct UnalignedPadded
{
    public byte B;
    public int I;

    [GpuDeviceFunction]
    public void SetB(byte b) => B = b;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct UnalignedPaddedOuter
{
    public byte A;
    public UnalignedPadded Inner;
}

// UnalignedInner at offset 2, which a 4-byte alignment does not divide either
[StructLayout(LayoutKind.Sequential, Pack = 2)]
public struct UnalignedPackTwo
{
    public short S;
    public UnalignedInner Inner;
}

// UnalignedInner at offset 4 of a Pack = 4 struct: aligned, called on the struct itself as before
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct AlignedInPacked
{
    public byte A;
    public UnalignedInner Inner;
}

public readonly partial struct UnalignedFrozen
{
    public readonly int X;

    public UnalignedFrozen(int x)
    {
        X = x;
    }

    public int Twice => X * 2;

    [GpuDeviceFunction]
    public int Plus(int k) => X + k;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct UnalignedFrozenHolder
{
    public byte A;
    public UnalignedFrozen Frozen;
}

public static class UnalignedInnerExtensions
{
    [GpuDeviceFunction]
    public static void BumpByRef(ref this UnalignedInner inner) => inner.X += 1;

    [GpuDeviceFunction]
    public static int ReadByIn(in this UnalignedInner inner) => inner.X + 100;
}

public static partial class UnalignedReceiverKernels
{
    [GpuKernel]
    public static void GetterKernel(UnalignedOuter[] d, int[] r)
    {
        r[0] = d[0].Inner.Twice;
    }

    [GpuKernel]
    public static void MethodKernel(UnalignedOuter[] d, int[] r)
    {
        r[0] = d[0].Inner.Plus(4);
    }

    [GpuKernel]
    public static void SetterKernel(UnalignedOuter[] d, int[] r)
    {
        d[0].Inner.Scaled = 30;
        r[0] = d[0].Inner.X;
    }

    [GpuKernel]
    public static void MutatingMethodKernel(UnalignedOuter[] d, int[] r)
    {
        d[0].Inner.Bump();
        r[0] = d[0].Inner.X;
    }

    // The argument writes the receiver before the call: the callee sees the written value
    [GpuKernel]
    public static void ArgumentWritesReceiverKernel(UnalignedOuter[] d, int[] r)
    {
        r[0] = d[0].Inner.Plus(d[0].Inner.X = 5);
    }

    // The change of the call is seen by the rest of the expression
    [GpuKernel]
    public static void ChangeSeenAfterCallKernel(UnalignedOuter[] d, int[] r)
    {
        r[0] = d[0].Inner.BumpGet() * 10 + d[0].Inner.X;
    }

    // The element is found once
    [GpuKernel]
    public static void ReceiverFoundOnceKernel(UnalignedOuter[] d, int[] r)
    {
        int k = 1;
        d[k++].Inner.Bump();
        d[k++].Inner.Scaled = 30;
        r[0] = k;
    }

    [GpuKernel]
    public static void PerThreadKernel(UnalignedOuter[] d)
    {
        int tid = ThreadIndex.X;
        d[tid].Inner.Bump();
        d[tid].Inner.Y = d[tid].Inner.Plus(tid);
    }

    [GpuKernel]
    public static void LocalReceiverKernel(UnalignedOuter[] d, int[] r)
    {
        var outer = d[0];
        outer.Inner.Bump();
        r[0] = outer.Inner.Twice;
        d[0] = outer;
    }

    [GpuDeviceFunction]
    public static void BumpThroughRef(ref UnalignedOuter outer) => outer.Inner.Bump();

    // C# calls the mutating method on a copy of a readonly receiver: the in parameter does not change
    [GpuDeviceFunction]
    public static int BumpThroughIn(in UnalignedOuter outer)
    {
        outer.Inner.Bump();
        return outer.Inner.X;
    }

    // A getter that writes nothing reads the in parameter itself; one that writes its receiver reads a copy
    [GpuDeviceFunction]
    public static int ReadThroughIn(in UnalignedOuter outer) => outer.Inner.Twice + outer.Inner.Counted;

    [GpuKernel]
    public static void ReferenceReceiverKernel(UnalignedOuter[] d, int[] r)
    {
        BumpThroughRef(ref d[0]);
        ref var outer = ref d[0];
        outer.Inner.Bump();
        r[0] = BumpThroughIn(in d[0]);
        r[1] = ReadThroughIn(in d[0]);
    }

    [GpuKernel]
    public static void OwnMemberKernel(UnalignedOuter[] d, int[] r)
    {
        d[0].BumpOwn();
        r[0] = d[0].OwnTwice;
    }

    [GpuKernel]
    public static void NestedPackedKernel(UnalignedNested[] d, int[] r)
    {
        d[0].Middle.Inner.Bump();
        r[0] = d[0].Middle.Inner.Twice;
    }

    [GpuKernel]
    public static void AlignedInsideUnalignedKernel(UnalignedDeep[] d, int[] r)
    {
        d[0].Holder.Inner.Bump();
        r[0] = d[0].Holder.Inner.Plus(d[0].Holder.K);
    }

    [GpuKernel]
    public static void PropertyChainKernel(UnalignedOuter[] d, int[] r)
    {
        r[0] = d[0].Inner.Pair.Sum;
    }

    [GpuKernel]
    public static void CompoundPropertyKernel(UnalignedOuter[] d, int[] r)
    {
        d[0].Inner.Scaled += 3;
        r[0] = ++d[0].Inner.Scaled;
        r[1] = d[0].Inner.Scaled++;
        r[2] = d[0].Inner.Scaled = 60;
        r[3] = d[0].Inner.X;
    }

    [GpuKernel]
    public static void CompoundReadOnlyGetterKernel(UnalignedOuter[] d, int[] r)
    {
        d[0].Inner.Tripled += 3;
        r[0] = ++d[0].Inner.Tripled;
        r[1] = d[0].Inner.Tripled++;
        r[2] = d[0].Inner.Tripled = 60;
        r[3] = d[0].Inner.X;
    }

    [GpuKernel]
    public static void ConstMemberKernel(UnalignedConstOuter[] d, int[] r)
    {
        d[0].Inner.Bump();
        r[0] = d[0].Inner.Next;
    }

    [GpuKernel]
    public static void DeconstructionSetterKernel(UnalignedOuter[] d, int[] r)
    {
        int x;
        (d[0].Inner.Scaled, x) = (30, 1);
        r[0] = d[0].Inner.X + x;
    }

    [GpuKernel]
    public static void ExtensionReceiverKernel(UnalignedOuter[] d, int[] r)
    {
        d[0].Inner.BumpByRef();
        r[0] = d[0].Inner.ReadByIn();
    }

    [GpuKernel]
    public static void MutatingGetterKernel(UnalignedOuter[] d, int[] r)
    {
        r[0] = d[0].Inner.Counted;
        r[1] = d[0].Inner.Y;
    }

    [GpuKernel]
    public static void ReadOnlyMemberKernel(UnalignedFrozenHolder[] h, UnalignedOuter[] d, int[] r)
    {
        r[0] = h[0].Frozen.Plus(1) + h[0].Frozen.Twice;
        r[1] = d[0].Inner.ReadSum();
    }

    [GpuKernel]
    public static void PackTwoKernel(UnalignedPackTwo[] d, int[] r)
    {
        d[0].Inner.Bump();
        r[0] = d[0].Inner.Plus(0);
    }

    // The address kept by the compound assignment reads X after X changes: 77 in C#. Not copied, so it faults on CUDA
    [GpuKernel]
    public static unsafe void AddressCompoundKernel(UnalignedAddressedOuter[] d, int[] r)
    {
        d[0].Inner.Address += 0;
        d[0].Inner.X = 77;
        r[0] = *(int*)d[0].Inner.Saved;
    }

    // A plain assignment calls only the setter, which keeps the value: the getter's address taking does not matter
    [GpuKernel]
    public static void AddressPlainKernel(UnalignedAddressedOuter[] d, int[] r)
    {
        d[0].Inner.Address = 9;
        r[0] = d[0].Inner.X;
    }

    // Writes after a call that was stored back, in the same statement list and after a compound assignment whose
    // getter and setter each store: each later write stays
    [GpuKernel]
    public static void WriteAfterStoreKernel(UnalignedOuter[] d, int[] r)
    {
        d[0].Inner.Bump();
        d[0].Inner.X = 5;
        d[1].Inner.Mirrored += 10;
        r[0] = d[0].Inner.X;
    }

    [GpuKernel]
    public static void PaddedMemberKernel(UnalignedPaddedOuter[] d)
    {
        d[0].Inner.SetB(5);
    }

    [GpuKernel]
    public static void AlignedControlKernel(AlignedInPacked[] d, int[] r)
    {
        d[0].Inner.Bump();
        r[0] = d[0].Inner.Plus(0);
    }

    [GpuKernel]
    public static void SeparateMemoryArgumentKernel(UnalignedOuter[] d, int[] r)
    {
        // An in argument that names a local cannot be the array element
        var other = d[1].Inner;
        d[0].Inner.Absorb(in other);

        // An array cannot point at a local
        var outer = d[0];
        r[0] = outer.Inner.AddFirst(r);
        d[0] = outer;
    }

    // Thread 0 calls on the unaligned struct, thread 1 the same member on an aligned one; both change X and then fail
    [GpuKernel]
    public static void ThrowAfterChangeKernel(UnalignedOuter[] d, AlignedInPacked[] a, int[] r, int k)
    {
        int tid = ThreadIndex.X;
        if (tid == 0)
        {
            r[0] = d[0].Inner.BumpThenDivide(k);
        }
        else if (tid == 1)
        {
            r[1] = a[0].Inner.BumpThenDivide(k);
        }
    }

    // The callee may reach the receiver through its argument: not copied, so it still faults on CUDA (the CPU paths
    // read the receiver's own change through the array, as C# does)
    [GpuKernel]
    public static void MayAliasArgumentKernel(UnalignedOuter[] d, int[] r)
    {
        r[0] = d[0].Inner.BumpAndReadThrough(d);
    }
}
