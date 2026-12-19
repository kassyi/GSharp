// The body of each method of Accesses (and of the structs) is the access whose plan ManagedRaceAccessPlanTests checks:
// which expressions the managed path reports to the race entries, in source order, and how
#nullable enable
using System;
using System.Threading;
using Kassyi.Curius.Core;

namespace ManagedRaceAccessCases;

public struct Inner
{
    public int Z;
}

public struct VolatileHolder
{
    public volatile int Flag;
    public int Plain;
}

public struct ExtensionOwner
{
    public int X;
}

public static class ExtensionOwnerProperties
{
    extension(ExtensionOwner owner)
    {
        public int ByValue => owner.X;
    }

    extension(ref ExtensionOwner owner)
    {
        public int ByReference => owner.X;
    }
}

public interface IHasProp
{
    int Prop { get; }
}

public struct PropPair : IHasProp
{
    public int X;

    public int Prop => X;
}

public class PropertyHolder
{
    public int Prop { get; set; }
}

public struct Pair
{
    public int X;
    public Inner Y;
    public int[] Data;

    public int ReadField() => X;

    public void WriteField(int v) => X = v;

    public int ReadThisField() => this.X;

    public int Prop { get; set; }

    public int? Value { get; set; }

    // Reads its own field only
    public int Doubled => X * 2;

    // The whole instance by value: a read of it
    public Pair Snapshot() => this;

    public int Calls;

    // A readonly member that calls a getter which changes the instance: C# works on a copy (CS8656), this cannot be a ref
    public readonly int TwiceMethod() => this.Next * 2;

    // Not readonly: it works on the variable it is called on
    public int Next
    {
        get
        {
            Calls++;
            return Calls;
        }
    }

    public void Mutate() => X = 1;

    public readonly int ReadOnlyMethod() => X;

    public static Pair Make(int x) => new() { X = x };
}

// Getters whose bodies change (or do not change) the instance they run on: the planner reads the receiver of a property
// as a read and a write only for the first kind
public struct GenericBox<T>
{
    public int Hits;

    public int Next
    {
        get
        {
            Hits++;
            return Hits;
        }
    }
}

public struct Indexed
{
    public int First;
    public int Second;

    public int this[int k]
    {
        get => k == 0 ? First : Second;
        set
        {
            if (k == 0) First = value; else Second = value;
        }
    }

    public void Set(int v) => First = v;
}

public struct AutoSetter
{
    public int Count { get; set; }

    public int Bump
    {
        get
        {
            Count = 5;
            return 1;
        }
    }
}

public struct ThisWriter
{
    public int X;

    public int Reset
    {
        get
        {
            this = default;
            return 1;
        }
    }

    public int ByRef
    {
        get
        {
            Helper(ref this);
            return 1;
        }
    }

    public int ByExtension
    {
        get
        {
            this.IncExt();
            return 1;
        }
    }

    private static void Helper(ref ThisWriter t) => t.X++;
}

public static class ThisWriterExtensions
{
    public static void IncExt(this ref ThisWriter s) => s.X++;
}

public struct InnerHolder
{
    public Pair Inner;

    public int Bumped
    {
        get
        {
            Inner.Mutate();
            return 1;
        }
    }
}

public struct Transitive
{
    public int Hits;

    public int NextHit
    {
        get
        {
            Hits++;
            return Hits;
        }
    }

    public int Plus => NextHit + 1;
}

public struct ViaRefLocal
{
    public int Hits;

    public int Via
    {
        get
        {
            ref int r = ref Hits;
            r++;
            return r;
        }
    }
}

public class CacheHolder
{
    public int Count;
}

// Getters that change nothing in the struct: a reference field is another object, ! and in change nothing
public struct ReadOnlyGetters
{
    public string? Name;
    public CacheHolder Cache;
    public int Hits;

    public int Length => Name!.Length;

    public int Counted
    {
        get
        {
            Cache.Count++;
            return 1;
        }
    }

    public int Summed => Add(in Hits);

    private static int Add(in int x) => x;
}

// A readonly set accessor runs on a readonly variable too, where it cannot change the struct: the receiver is only read.
// Value reads nothing of the struct, Counted has a getter that changes it
public struct ReadonlySetterBox
{
    public int[] Data;
    public int Calls;

    public int Value
    {
        get => Data[0];
        readonly set => Data[0] = value;
    }

    public int Counted
    {
        get
        {
            Calls++;
            return Data[0];
        }
        readonly set => Data[0] = value;
    }

    public int? Optional
    {
        get => Data[0] == 0 ? null : Data[0];
        readonly set => Data[0] = value ?? 0;
    }

    public int? CountedOptional
    {
        get
        {
            Calls++;
            return Data[0] == 0 ? null : Data[0];
        }
        readonly set => Data[0] = value ?? 0;
    }
}

public static unsafe class Accesses
{
    public static int GenericGetter(GenericBox<int>[] a, int i) => a[i].Next;

    public static int AutoSetterGetter(AutoSetter[] a, int i) => a[i].Bump;

    public static int ThisAssignGetter(ThisWriter[] a, int i) => a[i].Reset;

    public static int RefThisGetter(ThisWriter[] a, int i) => a[i].ByRef;

    public static int ExtensionOnThisGetter(ThisWriter[] a, int i) => a[i].ByExtension;

    public static int FieldMethodGetter(InnerHolder[] a, int i) => a[i].Bumped;

    public static int TransitiveGetter(Transitive[] a, int i) => a[i].Plus;

    public static int RefLocalGetter(ViaRefLocal[] a, int i) => a[i].Via;

    public static int NullForgivingGetter(ReadOnlyGetters[] a, int i) => a[i].Length;

    public static int ClassFieldGetter(ReadOnlyGetters[] a, int i) => a[i].Counted;

    public static int InArgumentGetter(ReadOnlyGetters[] a, int i) => a[i].Summed;

    public static int VolatileReadNamed(int[] a) => Volatile.Read(location: ref a[0]);

    public static void VolatileWriteNamed(int[] a, int v) => Volatile.Write(value: v, location: ref a[0]);

    // --- Reads ---

    public static int ArrayRead(int[] a, int i) => a[i];

    public static int SpanRead(Span<int> s, int i) => s[i];

    public static int ReadOnlySpanRead(ReadOnlySpan<int> s, int i) => s[i];

    public static int SharedMemoryRead(int i)
    {
        var shared = new SharedMemory<int>(8);
        return shared[i];
    }

    public static int PointerRead(int* p) => *p;

    public static int PointerElementRead(int* p, int i) => p[i];

    public static int PointerFieldRead(Pair* p) => p->X;

    public static int RefLocalRead(int[] a)
    {
        ref int r = ref a[0];
        return r;
    }

    public static int RefParameterRead(ref int r) => r;

    public static int InParameterRead(in int r) => r;

    public static int FieldOfElementRead(Pair[] a, int i) => a[i].X;

    public static int NestedFieldRead(Pair[] a, int i) => a[i].Y.Z;

    public static int NestedIndexRead(int[] a, int[] b, int i) => a[b[i]];

    public static int ArrayFieldElementRead(Pair[] a, int i, int j) => a[i].Data[j];

    public static int IndexFromEndRead(int[] a) => a[^1];

    public static int ByValueArgumentRead(int[] a, int i) => Consume(a[i]);

    public static int RefReturnRead(int[] a, int i) => RefAt(a, i);

    // The receiver of an extension with a receiver by value, and of a method outside the compilation, is read by the call
    public static int ExtensionReceiverRead(int[] a, int i) => a[i].Twice();

    public static string LibraryMethodReceiverRead(int[] a, int i) => a[i].ToString();

    // The receiver of a method of the user's code, or of an extension with a ref receiver, is passed by reference: the
    // callee reports
    public static int InstanceMethodReceiver(Pair[] a, int i) => a[i].ReadField();

    public static void RefExtensionReceiver(int[] a, int i) => a[i].Bump();

    // C# copies a readonly location to call a method that is not readonly on it: the copy reads the element. A readonly
    // method takes the element by reference and reports itself
    public static void ReadOnlySpanMutate(ReadOnlySpan<Pair> s, int i) => s[i].Mutate();

    public static int ReadOnlySpanReadOnlyMethod(ReadOnlySpan<Pair> s, int i) => s[i].ReadOnlyMethod();

    public static void InParameterMutate(in Pair p) => p.Mutate();

    public static int InParameterReadOnlyMethod(in Pair p) => p.ReadOnlyMethod();

    public static void WritableMutate(Pair[] a, int i) => a[i].Mutate();

    // An accessor reports nothing of its own: the property use reads or writes the receiver as a whole
    public static int PropertyRead(Pair[] a, int i) => a[i].Prop;

    // The indexer of a struct and a method of it are not reported as the receiver as a whole: the indexer accessor and
    // the method report the fields they touch themselves where they are device code, so nothing is marked
    public static int IndexerRead(Indexed[] a, int i, int k) => a[i][k];

    public static void IndexerWrite(Indexed[] a, int i, int k, int v) => a[i][k] = v;

    public static void StructMethodCall(Indexed[] a, int i, int v) => a[i].Set(v);

    // Nullable<T> is code outside the compilation: .Value and .HasValue read the element as a whole
    public static int NullableValue(int?[] a, int i) => a[i].Value;

    public static bool NullableHasValue(int?[] a, int i) => a[i].HasValue;

    public static int NullableStructValue(Pair?[] a, int i) => a[i]!.Value.X;

    public static int ExtensionByValueRead(ExtensionOwner[] a, int i) => a[i].ByValue;

    public static int ExtensionByReferenceRead(ExtensionOwner[] a, int i) => a[i].ByReference;

    public static void PropertyWrite(Pair[] a, int i, int v) => a[i].Prop = v;

    public static int ForgivingPropertyRead(Pair[] a, int i) => a[i]!.Prop;

    public static int ParenthesizedPropertyRead(Pair[] a, int i) => (a[i]).Prop;

    public static int CastPropertyRead(Pair[] a, int i) => ((Pair)a[i]).Prop;

    public static int RefConditionalPropertyRead(Pair[] a, Pair[] b, int i, bool c) => (c ? ref a[i] : ref b[i]).Prop;

    public static int InterfaceCastPropertyRead(PropPair[] a, int i) => ((IHasProp)a[i]).Prop;

    public static int? ConditionalAccessPropertyRead(Pair?[] a, int i) => a[i]?.Prop;

    public static int ForgivingClassPropertyRead(PropertyHolder[] a, int i) => a[i]!.Prop;

    public static int VolatileFieldRead(VolatileHolder[] a, int i) => a[i].Flag;

    public static void VolatileFieldWrite(VolatileHolder[] a, int i) => a[i].Flag = 1;

    public static int PlainFieldOfVolatileHolder(VolatileHolder[] a, int i) => a[i].Plain;

    public static void PropertyCompound(Pair[] a, int i, int v) => a[i].Prop += v;

    public static void PropertyIncrement(Pair[] a, int i) => a[i].Prop++;

    // A readonly set accessor does not change its receiver, so the receiver is read by reference (the variable of a
    // getter that changes it is still read and written)
    public static void ReadonlySetterWrite(in ReadonlySetterBox r, int v) => r.Value = v;

    public static void ReadonlySetterWriteElement(ReadonlySetterBox[] a, int i, int v) => a[i].Value = v;

    public static void ReadonlySetterCompound(in ReadonlySetterBox r, int v) => r.Value += v;

    public static void ReadonlySetterIncrement(in ReadonlySetterBox r) => r.Value++;

    public static void ReadonlySetterDeconstruction(in ReadonlySetterBox r, int[] scratch) =>
        (r.Value, scratch[0]) = (3, 4);

    public static int ReadonlySetterRead(ReadonlySetterBox[] a, int i) => a[i].Value;

    public static void ReadonlySetterMutatingGetterWrite(ReadonlySetterBox[] a, int i, int v) => a[i].Counted = v;

    public static void ReadonlySetterMutatingGetterCompound(ReadonlySetterBox[] a, int i, int v) => a[i].Counted += v;

    public static void ReadonlySetterMutatingGetterIncrement(ReadonlySetterBox[] a, int i) => a[i].Counted++;

    public static void ReadonlySetterMutatingGetterCompoundOnIn(in ReadonlySetterBox r, int v) => r.Counted += v;

    public static int ReadonlySetterMutatingGetterRead(ReadonlySetterBox[] a, int i) => a[i].Counted;

    public static int? ReadonlySetterCoalesce(ReadonlySetterBox[] a, int i) => a[i].Optional ??= 7;

    public static int? ReadonlySetterMutatingGetterCoalesce(ReadonlySetterBox[] a, int i) =>
        a[i].CountedOptional ??= 7;

    // A get accessor that may change its receiver works on the variable, or on a copy of a readonly one
    public static int MutatingGetterRead(Pair[] a, int i) => a[i].Next;

    public static int MutatingGetterOnReadOnly(in Pair p) => p.Next;

    public static int NonMutatingGetterRead(Pair[] a, int i) => a[i].Doubled;

    public static void CoalesceProperty(Pair[] a) => a[0].Value ??= 7;

    public static int CoalesceResult(int?[] a) => a[0] ??= 7;

    // A ref conditional over readonly references is a readonly reference: the getter works on a copy
    public static int ConditionalGetterOnIn(in Pair l, in Pair r, bool c) => (c ? ref l : ref r).Next;

    public static int ConditionalGetterOnElements(Pair[] a, bool c, int i, int j) => (c ? ref a[i] : ref a[j]).Next;

    // The fields of an out struct, assigned one by one, are not passed by ref before they are assigned
    public static void FillOut(out Pair p)
    {
        p.X = 1;
        p.Y.Z = 2;
    }

    public static int RefLocalPropertyRead(Pair[] a)
    {
        ref Pair r = ref a[0];
        return r.Prop;
    }

    // --- Writes ---

    public static void ArrayWrite(int[] a, int i, int v) => a[i] = v;

    public static void ArrayWriteFromElement(int[] a, int[] b, int i) => a[i] = b[i];

    public static void CompoundWrite(int[] a, int i, int v) => a[i] += v;

    public static void CompoundWriteFromElement(int[] a, int[] b, int i) => a[i] += b[i];

    public static void PostIncrement(int[] a, int i) => a[i]++;

    public static void PreDecrement(int[] a, int i) => --a[i];

    public static void FieldOfElementWrite(Pair[] a, int i, int v) => a[i].X = v;

    public static void NestedFieldCompound(Pair[] a, int i, int v) => a[i].Y.Z += v;

    public static void RefParameterWrite(ref int r, int v) => r = v;

    public static void OutParameterWrite(out int r, int v) => r = v;

    public static void PointerWrite(int* p, int v) => *p = v;

    public static void PointerElementWrite(int* p, int i, int v) => p[i] = v;

    public static void PointerFieldWrite(Pair* p, int v) => p->X = v;

    public static void RefLocalWrite(int[] a, int v)
    {
        ref int r = ref a[0];
        r = v;
    }

    public static void SpanWrite(Span<int> s, int i, int v) => s[i] = v;

    public static void RefConditionalWrite(int[] a, int[] b, bool c, int i) => (c ? ref a[i] : ref b[i]) = 1;

    public static int RefConditionalRead(int[] a, int[] b, bool c, int i, int j)
    {
        int v = c ? ref a[i] : ref b[j];
        return v;
    }

    public static void CoalesceElement(int?[] a, int i, int v) => a[i] ??= v;

    public static void RefConditionalUpdate(int[] a, int[] b, bool c, int i) => (c ? ref a[i] : ref b[i]) += 2;

    public static void ElementWithThrowingValue(int[] a, int i, int z) => a[i] = 5 / z;

    public static void ElementWithWritingValue(int[] a, int i) => a[i] = Bump(a);

    // a! is the target of the deconstruction: the suppression is the location, and a read of a! stays a read of a
    public static void ForgivingTarget(ref int[]? a, int[] other, int[] o) => (a!, o[0]) = (other, 1);

    public static int[] ForgivingRead(ref int[]? a) => a!;

    // The same target for an out parameter (which may not be passed by ref before it is assigned), with parentheses, and
    // as the receiver of a property
    public static void ForgivingOutTarget(out int[]? a, int[] other, int[] o) => (a!, o[0]) = (other, 1);

    // (a)! is not a suppression (it parses as a cast of !), a! in parentheses is
    public static void ParenthesizedForgivingTarget(ref int[]? a, int[] other, int[] o) => ((a!), o[0]) = (other, 1);

    public static void ForgivingPropertyTarget(Pair[] items, int[] scratch) => (items[0].Value!, scratch[0]) = (1, 2);

    public static void SwapElements(int[] a, int i, int j) => (a[i], a[j]) = (a[j], a[i]);

    // --- Named, not accessed ---

    public static void RefReassign(int[] a)
    {
        ref int r = ref a[0];
        r = ref a[1];
    }

    public static void RefArgument(int[] a, int i) => TakeRef(ref a[i]);

    public static void InArgumentWithoutKeyword(int[] a, int i) => TakeIn(a[i]);

    public static void AddressOf(int[] a, int i)
    {
        fixed (int* p = &a[i])
        {
        }
    }

    public static ref int RefReturn(int[] a, int i) => ref a[i];

    public static int LocalStructField()
    {
        Pair p = default;
        p.X = 1;
        return p.X;
    }

    public static Pair ObjectInitializer(int x) => new Pair { X = x };

    public static int LocalsOnly(int x, int y)
    {
        var z = x + y;
        z += 1;
        return z;
    }

    // --- Atomic operations ---

    public static void AddUnused(int[] a, int i) => Gpu.AtomicAdd(ref a[i], 1);

    public static int AddUsed(int[] a, int i) => Gpu.AtomicAdd(ref a[i], 1);

    public static void FloatAdd(float[] a, int i) => Gpu.AtomicAdd(ref a[i], 1f);

    public static void Subtract(int[] a, int i) => Gpu.AtomicSub(ref a[i], 1);

    public static void Reduce(int[] a, int i) => Gpu.ReductionAdd(ref a[i], 1);

    public static void Exchange(uint[] a, int i) => Gpu.AtomicExch(ref a[i], 7u);

    public static void Minimum(int[] a, int i) => Gpu.AtomicMin(ref a[i], 1);

    public static void Maximum(uint[] a, int i) => Gpu.AtomicMax(ref a[i], 1u);

    public static void MinimumUnsigned(uint[] a, int i) => Gpu.AtomicMin(ref a[i], 1u);

    public static void MinimumUnsignedLong(ulong[] a, int i) => Gpu.AtomicMin(ref a[i], 1ul);

    public static void MaximumUnsignedLong(ulong[] a, int i) => Gpu.AtomicMax(ref a[i], 1ul);

    public static void Increment(uint[] a, int i) => Gpu.AtomicInc(ref a[i], 9u);

    public static void Decrement(uint[] a, int i) => Gpu.AtomicDec(ref a[i], 9u);

    public static void And(int[] a, int i) => Gpu.AtomicAnd(ref a[i], 3);

    public static void Or(uint[] a, int i) => Gpu.AtomicOr(ref a[i], 3u);

    public static void Xor(ulong[] a, int i) => Gpu.AtomicXor(ref a[i], 3ul);

    public static int CompareSwap(int[] a, int i) => Gpu.AtomicCAS(ref a[i], 0, 1);

    public static void InterlockedAddUnused(long[] a, int i) => Interlocked.Add(ref a[i], 2L);

    public static int InterlockedIncrementUsed(int[] a, int i) => Interlocked.Increment(ref a[i]);

    public static void InterlockedDecrementUnused(int[] a, int i) => Interlocked.Decrement(ref a[i]);

    public static int InterlockedExchangeUsed(int[] a, int i) => Interlocked.Exchange(ref a[i], 5);

    public static int InterlockedCompareExchangeUsed(int[] a, int i) => Interlocked.CompareExchange(ref a[i], 1, 0);

    public static void InterlockedCompareExchangeUnused(int[] a, int i) => Interlocked.CompareExchange(ref a[i], 1, 0);

    public static void InterlockedCompareExchangeDiscarded(int[] a, int i) => _ = Interlocked.CompareExchange(ref a[i], 1, 0);

    public static void InterlockedOr(int[] a, int i) => Interlocked.Or(ref a[i], 4);

    public static long InterlockedRead(long[] a, int i) => Interlocked.Read(ref a[i]);

    public static ulong InterlockedReadIn(ulong[] a, int i) => Interlocked.Read(in a[i]);

    // The result of the discard assignment is the value of the return: the result of the atomic is used
    public static int ReturnedDiscardAssignment(int[] a)
    {
        return _ = Interlocked.Increment(ref a[0]);
    }

    public static void DiscardStatement(int[] a) => _ = Interlocked.Increment(ref a[0]);

    // Named arguments in another order than the parameters: the location is told by its parameter
    public static void ReorderedAdd(int[] a, int i) => Interlocked.Add(value: 5, location1: ref a[i]);

    public static void ReorderedCompareExchange(int[] a, int i) =>
        Interlocked.CompareExchange(comparand: 1, location1: ref a[i], value: 9);

    // Where the result is dropped without being an expression statement of a method
    public static void VoidLambda(int[] a, int i)
    {
        Action f = () => Gpu.AtomicAdd(ref a[i], 1);
        f();
    }

    public static int LambdaWithResult(int[] a, int i)
    {
        Func<int> f = () => Interlocked.Add(ref a[i], 1);
        return f();
    }

    public static void VoidLocalFunction(int[] a, int i)
    {
        void Local() => Interlocked.Add(ref a[i], 1);
        Local();
    }

    public static void ForIncrementor(int[] a, int i)
    {
        for (var k = 0; k < 2; Interlocked.Increment(ref a[i]))
        {
            k++;
        }
    }

    public static void ParenthesizedDiscard(int[] a, int i) => _ = (Interlocked.Add(ref a[i], 1));

    // The overloads for the narrow integers and the native ones
    public static void ByteExchange(byte[] a, int i) => Interlocked.Exchange(ref a[i], (byte)3);

    public static void ShortCompareExchange(short[] a, int i) => Interlocked.CompareExchange(ref a[i], (short)1, (short)0);

    public static void NativeIntExchange(nint[] a, int i) => Interlocked.Exchange(ref a[i], 5);

    public static int VolatileRead(int[] a, int i) => Volatile.Read(ref a[i]);

    public static void VolatileWrite(int[] a, int i) => Volatile.Write(ref a[i], 3);

    // Not the atomic of Kassyi.Curius.Core or System.Threading
    public static void OtherAtomic(int[] a, int i) => Elsewhere.Interlocked.Add(ref a[i], 1);

    public static int Consume(int x) => x;

    public static int Twice(this int x) => x * 2;

    public static void Bump(this ref int x) => x++;

    public static void TakeRef(ref int x)
    {
    }

    public static void TakeIn(in int x)
    {
    }

    public static ref int RefAt(int[] a, int i) => ref a[i];

    // Writes memory and returns 1
    public static int Bump(int[] o)
    {
        o[1] = 5;
        return 1;
    }
}

namespace Elsewhere
{
    public static class Interlocked
    {
        public static int Add(ref int location, int value) => location += value;
    }
}
