using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Layout;

// The receivers and arguments that UnalignedReceiver plans: each statement of Calls is one call, named by the comment
// above it
public struct UnalignedCaseInner
{
    public int X;

    public int Twice => X * 2;

    public int Counted
    {
        get
        {
            X += 1;
            return X;
        }
    }

    public int Scaled
    {
        get => X * 3;
        set => X = value / 3;
    }

    public int[] Items
    {
        get => [];
        set => X = value.Length;
    }

    public void Bump() => X += 1;

    public readonly int ReadX() => X;

    // Writes no field of this, but writes through the array
    public readonly void WriteArray(int[] values) => values[0] = X;

    public void TakeArray(int[] values) => X += values[0];

    public void TakeSpan(Span<int> values) => X += values[0];

    public void TakeIn(in UnalignedCaseInner other) => X += other.X;

    public void TakeRef(ref int value) => X += value++;

    // An atomic on a field of this, which other threads see when the receiver is theirs too
    public void AtomicBump() => Interlocked.Increment(ref X);

    // The address of a field, which on a copy would outlive the copy
    public unsafe int* Address() => null;

    public unsafe int* AddressProperty => null;

    // A barrier between reads: another thread's write before it must be seen after it
    public readonly int BarrierRead()
    {
        Gpu.SyncThreads();
        return X;
    }

    // A fence, which no name prefix of IsMemoryIntrinsic matches
    public readonly int GpuFencedRead()
    {
        Gpu.ThreadFence();
        return X;
    }

    public int VolatileRead() => Volatile.Read(ref X);

    public readonly int FencedRead()
    {
        Thread.MemoryBarrier();
        return X;
    }

    public void GpuAtomicBump() => Gpu.AtomicAdd(ref X, 1);

    // An atomic whose name has no Atomic prefix
    public void GpuReductionBump() => Gpu.ReductionAdd(ref X, 1);

    // A readonly member whose only exchange with other threads is a reduction through an array
    public readonly int ReductionRead(int[] flags)
    {
        Gpu.ReductionAdd(ref flags[0], 1);
        return X;
    }

    public int AtomicCount => Interlocked.Increment(ref X);

    // A device function of another assembly, whose body is not seen here
    public readonly uint Mu() => CooperativeMath.ComputeMontgomeryMu((uint)X | 1u);

    // A delegate, whose target is not known here
    public void Delegated()
    {
        Func<int, int> step = static value => value + 1;
        X = step(X);
    }

    // The address of a field leaves as an out pointer, or as a number that no type in the signature shows
    public unsafe void AddressOut(out int* address) => address = null;

    public unsafe long AddressOfCopy()
    {
        var copy = this;
        return (long)&copy.X;
    }

    public unsafe long AddressThroughUnsafe() => (long)Unsafe.AsPointer(ref X);

    public unsafe long AddressGetter
    {
        get
        {
            fixed (int* address = &X)
            {
                return (long)address;
            }
        }
    }

    public unsafe long AddressSetter
    {
        get => 0;
        set
        {
            fixed (int* address = &X)
            {
                X = (int)((long)address ^ value);
            }
        }
    }

    // The getter takes an address, the setter does not: a compound assignment runs both on the copy
    public unsafe long AddressThenStore
    {
        get
        {
            fixed (int* address = &X)
            {
                return (long)address;
            }
        }
        set => X = (int)value;
    }

    // The address is taken one call further down, by a getter, an indexer, a constructor or an operator
    public long ReadsAddressGetter() => AddressGetter;

    public unsafe long this[int offset]
    {
        get
        {
            fixed (int* address = &X)
            {
                return (long)address + offset;
            }
        }
    }

    public long ReadsIndexer() => this[0];

    public long BoxesAddress() => new UnalignedCaseBox(ref X).Address;

    public long AddsAddress() => default(UnalignedCaseBox) + X;

    // Gpu.CopyAsync writes its destination after it returns
    public void CopiesInto(int[] source) => Gpu.CopyAsync(ref X, in source[0]);

    // Gpu.ConvertToSharedMemory turns the address into a number
    public long SharedAddress() => (long)Gpu.ConvertToSharedMemory(ref X);

    // Gpu.LoadCachedGlobal and StoreCachedGlobal need the address to be in global memory, which a copy is not
    public int CachedRead() => Gpu.LoadCachedGlobal(ref X);

    public void CachedWrite() => Gpu.StoreCachedGlobal(ref X, 1);

    [UnscopedRef]
    public ref int Field() => ref X;
}

public struct UnalignedCaseHolder
{
    public int[] Items;
    public int Count;

    public void Bump() => Count += 1;

    public int Length => Items.Length;

    // Writes no field of this, but writes through the array it holds
    public readonly int Poke
    {
        get
        {
            Items[0] = 9;
            return Count;
        }
    }
}

// Takes the address of what it is given by reference, in its constructor and in its operator
public struct UnalignedCaseBox
{
    public long Address;

    public unsafe UnalignedCaseBox(ref int value) => Address = (long)Unsafe.AsPointer(ref value);

    public static unsafe long operator +(UnalignedCaseBox box, in int value)
    {
        fixed (int* address = &value)
        {
            return box.Address + (long)address;
        }
    }
}

// An mbarrier object, which lives at its address
public struct UnalignedCaseBarrier
{
    public ulong State;

    public void Init() => Gpu.MBarrierInit(ref State, 1);

    public void Arrive() => Gpu.MBarrierArrive(ref State);

    public void Wait() => Gpu.MBarrierWait(ref State, 0);
}

// A fixed-size buffer: fixed takes the address of a field without &
public unsafe struct UnalignedCaseBuffered
{
    public fixed int Buffer[2];

    public long Address()
    {
        fixed (int* address = Buffer)
        {
            return (long)address;
        }
    }
}

// A volatile field one struct further down
public struct UnalignedCaseFlaggedHolder
{
    public UnalignedCaseFlagged Flagged;

    public readonly int ReadFlag() => Flagged.Flag;
}

// A volatile field: a member may wait for another thread's write of it
public struct UnalignedCaseFlagged
{
    public volatile int Flag;

    public readonly int ReadFlag() => Flag;
}

public static class UnalignedCaseExtensions
{
    // The array argument binds d, the third parameter of the static method
    public static void Ext(this ref UnalignedCaseInner self, int a, UnalignedCasePacked[] d) => self.X += a + d.Length;

    // The second array of the expanded form binds the params parameter past the end
    public static void ExtParams(this ref UnalignedCaseInner self, params int[][] arrays) => self.X += arrays.Length;
}

public readonly struct UnalignedCaseFrozen
{
    public readonly int X;

    public int Plus(int k) => X + k;
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct UnalignedCasePacked
{
    public byte A;
    public UnalignedCaseInner Inner;
    public UnalignedCaseHolder Holder;
    public UnalignedCaseFrozen Frozen;
    public UnalignedCaseFlagged Flagged;
    public UnalignedCaseFlaggedHolder FlaggedHolder;
    public UnalignedCaseBuffered Buffered;
    public UnalignedCaseBarrier Barrier;
}

// A ref field at an odd offset: the packing places the reference; where the struct it refers to lies is decided where
// the ref was taken
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public ref struct UnalignedCaseRefHolder
{
    public byte A;
    public ref UnalignedCaseInner Target;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct UnalignedCaseAligned
{
    public byte A;
    public UnalignedCaseInner Inner;
}

// Not an unsafe class: the rows bind in a safe context, as user code does, and only the calls with pointers in their
// signature sit in unsafe blocks
public static class UnalignedReceiverCalls
{
    public static UnalignedCasePacked Make() => default;

    public static void Calls(UnalignedCasePacked[] d, UnalignedCaseAligned[] a, int[] values, Span<int> span,
        ref UnalignedCasePacked byRef, UnalignedCaseRefHolder refHolder)
    {
        var local = d[0];
        var other = d[1].Inner;
        var count = 3;

        // ElementBump
        d[0].Inner.Bump();
        // RefFieldBump
        refHolder.Target.Bump();
        var toElement = new UnalignedCaseRefHolder { Target = ref d[0].Inner };
        // RefFieldToElementBump
        toElement.Target.Bump();
        // AlignedBump
        a[0].Inner.Bump();
        // ElementArray
        d[0].Inner.TakeArray(values);
        // LocalArray
        local.Inner.TakeArray(values);
        // LocalSpan
        local.Inner.TakeSpan(span);
        // ElementInLocal
        d[0].Inner.TakeIn(in other);
        // ElementInElement
        d[0].Inner.TakeIn(in d[1].Inner);
        // LocalRefSameLocal
        local.Inner.TakeRef(ref local.Inner.X);
        // LocalRefOtherLocal
        local.Inner.TakeRef(ref count);
        // ElementRefLocal
        d[0].Inner.TakeRef(ref count);
        // ReferenceRefElement
        byRef.Inner.TakeRef(ref d[0].Inner.X);
        // ElementRefReturn
        _ = d[0].Inner.Field();
        // ElementHolderBump
        d[0].Holder.Bump();
        // LocalHolderBump
        local.Holder.Bump();
        // ElementConstGetter
        _ = d[0].Inner.Twice;
        // ElementHolderConstGetter
        _ = d[0].Holder.Length;
        // ElementMutatingGetter
        _ = d[0].Inner.Counted;
        // ValueMutatingGetter
        _ = Make().Inner.Counted;
        // ElementReadOnlyGetterWritingArray
        _ = d[0].Holder.Poke;
        // LocalReadOnlyGetterWritingArray
        _ = local.Holder.Poke;
        // ElementReadOnlyMethod
        d[0].Inner.ReadX();
        // LocalReadOnlyMethodWritingArray
        local.Inner.WriteArray(values);
        // ElementReadOnlyStructMethod
        d[0].Frozen.Plus(1);
        // unsafe blocks only around the members with pointers in their signature: an unsafe context changes how some
        // forms bind (stackalloc), and the other rows keep the safe one
        unsafe
        {
            // ElementPointerReturn
            _ = d[0].Inner.Address();
            // ElementPointerGetter
            _ = d[0].Inner.AddressProperty;
        }

        // ElementExtensionArray
        d[0].Inner.Ext(1, d);
        // LocalExtensionArray
        local.Inner.Ext(1, d);
        // ElementAtomic
        d[0].Inner.AtomicBump();
        // LocalAtomic
        local.Inner.AtomicBump();
        // ElementVolatileRead
        d[0].Flagged.ReadFlag();
        // ElementNestedVolatileRead
        d[0].FlaggedHolder.ReadFlag();
        // ElementBarrierRead
        d[0].Inner.BarrierRead();
        // ElementGpuFencedRead
        d[0].Inner.GpuFencedRead();
        // ElementVolatileReadCall
        d[0].Inner.VolatileRead();
        // ElementFencedRead
        d[0].Inner.FencedRead();
        // ElementGpuAtomic
        d[0].Inner.GpuAtomicBump();
        // ElementGpuReduction
        d[0].Inner.GpuReductionBump();
        // ElementReadOnlyReduction
        d[0].Inner.ReductionRead(values);
        // ElementAtomicGetter
        _ = d[0].Inner.AtomicCount;
        // LocalAtomicGetter
        _ = local.Inner.AtomicCount;
        // LocalImported
        local.Inner.Mu();
        // LocalDelegated
        local.Inner.Delegated();
        unsafe
        {
            // ValuePointerOut
            Make().Inner.AddressOut(out _);
        }

        // LocalAddressOfCopy
        local.Inner.AddressOfCopy();
        // LocalAddressThroughUnsafe
        local.Inner.AddressThroughUnsafe();
        // LocalFixedBuffer
        local.Buffered.Address();
        // LocalAddressGetter
        _ = local.Inner.AddressGetter;
        // LocalAddressSetter
        local.Inner.AddressSetter = 1;
        // LocalAddressCompound
        local.Inner.AddressThenStore += 0;
        // LocalAddressStep
        local.Inner.AddressThenStore++;
        // LocalAddressPlain
        local.Inner.AddressThenStore = 1;
        // ElementAddressPlain
        d[0].Inner.AddressThenStore = 1;
        // LocalNestedGetter
        local.Inner.ReadsAddressGetter();
        // LocalNestedIndexer
        local.Inner.ReadsIndexer();
        // LocalNestedConstructor
        local.Inner.BoxesAddress();
        // LocalNestedOperator
        local.Inner.AddsAddress();
        // LocalCopyAsync
        local.Inner.CopiesInto(values);
        // LocalConvertToShared
        local.Inner.SharedAddress();
        // LocalCachedRead
        local.Inner.CachedRead();
        // LocalCachedWrite
        local.Inner.CachedWrite();
        // LocalMBarrierInit
        local.Barrier.Init();
        // LocalMBarrierArrive
        local.Barrier.Arrive();
        // LocalMBarrierWait
        local.Barrier.Wait();
        // LocalExtensionParams
        local.Inner.ExtParams(values, values);
        // ElementSetter
        d[0].Inner.Scaled = 30;
        // ElementArraySetter
        d[0].Inner.Items = values;
        // LocalArraySetter
        local.Inner.Items = values;
    }
}
