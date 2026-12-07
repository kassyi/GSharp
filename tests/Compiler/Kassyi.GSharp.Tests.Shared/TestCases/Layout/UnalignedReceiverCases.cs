using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading;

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
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct UnalignedCaseAligned
{
    public byte A;
    public UnalignedCaseInner Inner;
}

public static class UnalignedReceiverCalls
{
    public static UnalignedCasePacked Make() => default;

    public static void Calls(UnalignedCasePacked[] d, UnalignedCaseAligned[] a, int[] values, Span<int> span,
        ref UnalignedCasePacked byRef)
    {
        var local = d[0];
        var other = d[1].Inner;
        var count = 3;

        // ElementBump
        d[0].Inner.Bump();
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
        // ElementPointerReturn
        _ = d[0].Inner.Address();
        // ElementPointerGetter
        _ = d[0].Inner.AddressProperty;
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
        // ElementSetter
        d[0].Inner.Scaled = 30;
        // ElementArraySetter
        d[0].Inner.Items = values;
        // LocalArraySetter
        local.Inner.Items = values;
    }
}
