#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for a call whose arguments must keep the C# order because one writes what another reads. Each
/// kernel passes an argument of another form (a temporary by <c>in</c>, a converted value, a location, a struct copy, a
/// constant, a receiver, ...), so a change of when an argument is evaluated must not change how it is passed or how long
/// its temporary lives. <c>o[0]</c> is the result.
/// </summary>
public static unsafe partial class SequencedArgumentDifferentialKernels
{
    // Not inlined, so that the temporaries it returns a reference to need an address
    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ref readonly int MaxOf(in int a, in int b) => ref a > b ? ref a : ref b;

    [GpuDeviceFunction]
    private static ref readonly int MaxOfThree(in int a, in int b, in int c = 100) => ref MaxOf(in MaxOf(in a, in b), in c);

    [GpuDeviceFunction]
    private static ref readonly long MaxOfLong(in long a, in long b) => ref a > b ? ref a : ref b;

    [GpuDeviceFunction]
    private static int Plus(in int a, int b) => a + b;

    [GpuDeviceFunction]
    private static int PlusLong(in long a, int b) => (int)a + b;

    [GpuDeviceFunction]
    private static int Digits(int a, int b, int c) => a * 100 + b * 10 + c;

    [GpuDeviceFunction]
    private static int DigitsIn(in int a, int b) => a * 10 + b;

    // The temporary of i + 1 is what MaxOf returns, and Plus reads it after the call of MaxOf ended
    [GpuKernel]
    public static void ReturnedTemporaryKernel(int[] o, int x)
    {
        int i = x;
        o[0] = Plus(in MaxOf(i + 1, i++), 3);
    }

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int HundredsIn(in int a, in int b) => a * 100 + b;

    // Two such references at once: the temporaries of the first call must outlive the second call, which may otherwise
    // take their place on the stack
    [GpuKernel]
    public static void ReturnedTemporariesKernel(int[] o, int x)
    {
        int i = x;
        int j = x;
        o[0] = HundredsIn(in MaxOf(i + 1, i++), in MaxOf(j + 7, j++));
    }

    // The constant is the argument that MaxOfThree returns
    [GpuKernel]
    public static void ReturnedConstantKernel(int[] o, int x)
    {
        int i = x;
        o[0] = Plus(in MaxOfThree(i + 1, i++, 100), 3);
    }

    // The default value of the omitted parameter is the argument that MaxOfThree returns
    [GpuKernel]
    public static void ReturnedDefaultKernel(int[] o, int x)
    {
        int i = x;
        o[0] = Plus(in MaxOfThree(i + 1, i++), 3);
    }

    // An int passed to an in long parameter is a converted temporary
    [GpuKernel]
    public static void ReturnedConversionKernel(int[] o, int x)
    {
        int i = x;
        o[0] = PlusLong(in MaxOfLong(i, i++), 3);
    }

    [GpuDeviceFunction]
    private static ref int Select(ref int a, ref int b, int first, int second) => ref first > second ? ref b : ref a;

    // The call is the target of an assignment, so it must stay the variable itself
    [GpuKernel]
    public static void ReturnedVariableKernel(int[] o, int x)
    {
        int a = 1;
        int b = 2;
        int i = x;
        Select(ref a, ref b, i, i++) += 5;
        o[0] = a * 10 + b;
    }

    [GpuKernel]
    public static void NamedArgumentsKernel(int[] o, int x)
    {
        int i = x;
        o[0] = Digits(c: i++, a: i, b: i++);
    }

    [GpuDeviceFunction]
    private static int Bump(ref SequencedArgumentPair pair)
    {
        pair.X += 10;
        return pair.X;
    }

    [GpuDeviceFunction]
    private static int ReadPair(SequencedArgumentPair pair, int b) => pair.X * 100 + b;

    [GpuKernel]
    public static void StructCopyKernel(int[] o, int x)
    {
        var pair = new SequencedArgumentPair { X = x };
        o[0] = ReadPair(pair, Bump(ref pair));
    }

    [GpuDeviceFunction]
    private static int AddTo(ref int target, int value)
    {
        target += value;
        return target;
    }

    // The variable is found first and written by the second argument; the call then reads what was written
    [GpuKernel]
    public static void VariableKernel(int[] o, int x)
    {
        int i = x;
        o[0] = AddTo(ref i, i++);
    }

    [GpuDeviceFunction]
    private static int DigitsAt(Span<int> values, int first, int second) => values[first] * 10 + values[second];

    [GpuKernel]
    public static void StackArrayKernel(int[] o, int x)
    {
        Span<int> values = stackalloc int[4];
        for (int j = 0; j < 4; j++)
        {
            values[j] = j + x;
        }

        int k = 0;
        o[0] = DigitsAt(values, k++, k);
    }

    [GpuDeviceFunction]
    private static int DigitsAtPointers(int* first, int* second) => *first * 10 + *second;

    [GpuKernel]
    public static void PointerKernel(int[] o, int x)
    {
        int* values = stackalloc int[4];
        for (int j = 0; j < 4; j++)
        {
            values[j] = j + x;
        }

        int* p = values;
        o[0] = DigitsAtPointers(p++, p);
    }

    [GpuDeviceFunction]
    private static int DigitsThen(this int a, int b) => a * 10 + b;

    [GpuDeviceFunction]
    private static ref readonly int Larger(in this int a, in int b) => ref a > b ? ref a : ref b;

    [GpuKernel]
    public static void ValueReceiverKernel(int[] o, int x)
    {
        int i = x;
        o[0] = i.DigitsThen(i++);
    }

    [GpuKernel]
    public static void ReturnedReceiverKernel(int[] o, int x)
    {
        int i = x;
        o[0] = Plus(in (i + 1).Larger(i++), 3);
    }

    [GpuDeviceFunction]
    private static int Weighted(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j) =>
        a + b * 2 + c * 3 + d * 4 + e * 5 + f * 6 + g * 7 + h * 8 + i * 9 + j * 10;

    [GpuKernel]
    public static void ManyArgumentsKernel(int[] o, int x)
    {
        int i = x;
        o[0] = Weighted(i++, i++, i++, i++, i++, i++, i++, i++, i++, i++);
    }

    [GpuDeviceFunction]
    private static int DigitsUnless(int[]? values, int a, int b) => values is null ? a * 10 + b : -1;

    [GpuKernel]
    public static void NullLiteralKernel(int[] o, int x)
    {
        int i = x;
        o[0] = DigitsUnless(null, i, i++);
    }

    [GpuKernel]
    public static void DelegateKernel(int[] o, int x)
    {
        int i = x;
        Func<int, int, int> digits = (a, b) => a * 10 + b;
        o[0] = digits(i, i++);
    }

    [GpuDeviceFunction]
    private static int Assign(ref SequencedArgumentPair pair, int value)
    {
        pair.Property = value;
        return value;
    }

    // A property passed to an in parameter is a value: the copy is taken before the second argument writes the property
    [GpuKernel]
    public static void PropertyKernel(int[] o, int x)
    {
        var pair = new SequencedArgumentPair { Property = x };
        o[0] = DigitsIn(pair.Property, Assign(ref pair, 9));
    }

    [GpuDeviceFunction]
    private static int ReadAfterAssign(in int value, ref SequencedArgumentPair pair)
    {
        pair.Property = 9;
        return value * 10 + pair.Property;
    }

    // No argument writes, so the call is written as it is; the callee writes the property the copy was taken from
    [GpuKernel]
    public static void PropertyWrittenByCalleeKernel(int[] o, int x)
    {
        var pair = new SequencedArgumentPair { Property = x };
        o[0] = ReadAfterAssign(pair.Property, ref pair);
    }

    [GpuDeviceFunction]
    private static int ReadAfterSet(in int value, ref int variable)
    {
        variable = 9;
        return value * 10 + variable;
    }

    // A cast to the type that the variable has is a value as well
    [GpuKernel]
    public static void CastWrittenByCalleeKernel(int[] o, int x)
    {
        int i = x;
        o[0] = ReadAfterSet((int)i, ref i);
    }

    [GpuDeviceFunction]
    private static int ReadAfterSetNative(in long value, ref nint variable)
    {
        variable = 9;
        return (int)value * 10 + (int)variable;
    }

    // The receiver lies at an unaligned offset, so the call is made on a copy after its arguments
    [GpuKernel]
    public static void CastToUnalignedReceiverKernel(int[] o, int x)
    {
        int i = x;
        var packed = new SequencedArgumentUnaligned();
        packed.Inner.Y = 1;
        o[0] = packed.Inner.AddAfterAssign((int)i, ref i);
    }

    // x! is the variable x, so the callee sees its own write to x through the in parameter
    [GpuKernel]
    public static void SuppressedToUnalignedReceiverKernel(int[] o, int x)
    {
        int i = x;
        var packed = new SequencedArgumentUnaligned();
        packed.Inner.Y = 1;
        o[0] = packed.Inner.AddAfterAssign(i!, ref i);
    }

    [GpuKernel]
    public static void InSuppressedToUnalignedReceiverKernel(int[] o, int x)
    {
        int i = x;
        var packed = new SequencedArgumentUnaligned();
        packed.Inner.Y = 1;
        o[0] = packed.Inner.AddAfterAssign(in i!, ref i);
    }

    [GpuKernel]
    public static void MemberOfSuppressedToUnalignedReceiverKernel(int[] o, int x)
    {
        var pair = new SequencedArgumentPair { X = x };
        var packed = new SequencedArgumentUnaligned();
        packed.Inner.Y = 1;
        o[0] = packed.Inner.AddAfterAssign(pair!.X, ref pair.X);
    }

    [GpuKernel]
    public static void NullableSuppressedToUnalignedReceiverKernel(int[] o, int x)
    {
        int? i = x;
        var packed = new SequencedArgumentUnaligned();
        packed.Inner.Y = 1;
        o[0] = packed.Inner.AddNullableAfterAssign(i!, ref i);
    }

    // The keyword field names the backing field, a variable too
    [GpuKernel]
    public static void FieldKeywordToUnalignedReceiverKernel(int[] o, int x)
    {
        var holder = new SequencedArgumentFieldKeyword();
        holder.Property = x;
        o[0] = holder.Result;
    }

    // A cast is a value, also with ! inside or around it
    [GpuKernel]
    public static void CastOfSuppressedWrittenByCalleeKernel(int[] o, int x)
    {
        int i = x;
        o[0] = ReadAfterSet((int)i!, ref i);
    }

    [GpuKernel]
    public static void SuppressedCastWrittenByCalleeKernel(int[] o, int x)
    {
        int i = x;
        o[0] = ReadAfterSet(((int)i)!, ref i);
    }

    [GpuDeviceFunction]
    private static int Increment(ref int variable) => ++variable;

    // ref i! is a write to i, which the arguments beside it read
    [GpuKernel]
    public static void SuppressedWrittenByArgumentKernel(int[] o, int x)
    {
        int i = x;
        o[0] = Digits(i, Increment(ref i!), i);
    }

    // The receiver x! is the variable x: it is unaligned as x is, so the call is made on a copy that is stored back
    [GpuKernel]
    public static void UnalignedSuppressedReceiverKernel(int[] o, int x)
    {
        int i = x;
        var packed = new SequencedArgumentUnaligned();
        packed.Inner.Y = 1;
        int returned = packed.Inner!.AddAfterAssign(i, ref i);
        o[0] = returned * 1000 + packed.Inner.Y;
    }

    [GpuKernel]
    public static void UnalignedReceiverOfSuppressedHolderKernel(int[] o, int x)
    {
        int i = x;
        var packed = new SequencedArgumentUnaligned();
        packed.Inner.Y = 1;
        int returned = packed!.Inner.AddAfterAssign(i, ref i);
        o[0] = returned * 1000 + packed.Inner.Y;
    }

    [GpuKernel]
    public static void GetterOfUnalignedSuppressedReceiverKernel(int[] o, int x)
    {
        var packed = new SequencedArgumentUnaligned();
        packed.Inner.Y = x;
        int returned = packed.Inner!.Next;
        o[0] = returned * 100 + packed.Inner.Y;
    }

    // The getter writes the field that the arguments beside it read
    [GpuKernel]
    public static void SuppressedGetterWritesArgumentKernel(int[] o, int x)
    {
        var counter = new SequencedArgumentCounter { Count = x };
        o[0] = Digits(counter.Count, counter.Next!.X, counter.Count);
    }

    // A nint converted to long is a value as well; both are one type in C++
    [GpuKernel]
    public static void ConvertedWrittenByCalleeKernel(int[] o, int x)
    {
        nint n = x;
        o[0] = ReadAfterSetNative(n, ref n);
    }

    [GpuDeviceFunction]
    private static int ReadAfterOverwriteCells(in int value, int a, int b, ref SequencedArgumentCellHolder holder)
    {
        var cells = new SequencedArgumentCells();
        cells[0] = 9;
        holder.Cells = cells;
        return value * 100 + a * 10 + b;
    }

    // An element of an [InlineArray] property is a value: the in parameter is a copy that the callee cannot change
    [GpuKernel]
    public static void InlineArrayPropertyElementSequencedKernel(int[] o, int x)
    {
        var holder = new SequencedArgumentCellHolder();
        var cells = new SequencedArgumentCells();
        cells[0] = x;
        holder.Cells = cells;
        int i = 1;
        o[0] = ReadAfterOverwriteCells(holder.Cells[0], i++, i, ref holder);
    }

    // The same element in a call whose arguments need no order
    [GpuKernel]
    public static void InlineArrayPropertyElementKernel(int[] o, int x)
    {
        var holder = new SequencedArgumentCellHolder();
        var cells = new SequencedArgumentCells();
        cells[0] = x;
        holder.Cells = cells;
        o[0] = ReadAfterOverwriteCells(holder.Cells[0], 1, 2, ref holder);
    }

    [GpuDeviceFunction]
    private static void StoreDigits(ref int target, int value) => target = value * 10 + 1;

    [GpuDeviceFunction]
    private static int ReadAfterStore(in int value, int a, ref int target)
    {
        target = 9;
        return value * 100 + a;
    }

    // An element of an array chosen by a conditional is a variable: ref passes the element itself
    [GpuKernel]
    public static void RefElementOfConditionalArrayKernel(int[] o, int x)
    {
        o[0] = 0;
        StoreDigits(ref (x > 100 ? o : o)[0], x);
    }

    // The same element passed by in is the variable, so the callee's write through ref o[0] shows through it
    [GpuKernel]
    public static void InElementOfConditionalArrayKernel(int[] o, int x)
    {
        o[0] = x;
        o[0] = ReadAfterStore((x > 100 ? o : o)[0], 2, ref o[0]);
    }

    // As above, beside an increment
    [GpuKernel]
    public static void InElementOfConditionalArraySequencedKernel(int[] o, int x)
    {
        o[0] = x;
        int i = 2;
        o[0] = ReadAfterStore((x > 100 ? o : o)[0], i++, ref o[i - 3]);
    }

    [GpuDeviceFunction]
    private static int ReadAfterAssignPacked(in int value, ref SequencedArgumentPacked packed)
    {
        packed.Property = 9;
        return value * 10 + packed.Property;
    }

    // The property is at offset 1, so no reference to an int can be bound to it
    [GpuKernel]
    public static void PackedPropertyKernel(int[] o, int x)
    {
        var packed = new SequencedArgumentPacked { Head = 1, Property = x };
        o[0] = ReadAfterAssignPacked(packed.Property, ref packed);
    }

    [GpuDeviceFunction]
    private static int Apply(Func<int, int> function, int a, int b) => function(a) * 10 + b;

    // The delegate moves into the list with i and i++; on CUDA its type has no name
    [GpuKernel]
    public static void DelegateArgumentKernel(int[] o, int x)
    {
        int i = x;
        Func<int, int> next = v => v + 1;
        o[0] = Apply(next, i, i++);
    }

    // The sum moves into the list as the address of a temporary, and i as its own address, which sees i++
    [GpuKernel]
    public static void DelegateWithInParameterKernel(int[] o, int x)
    {
        int i = x;
        SequencedArgumentInDelegate digits = static (in int a, int b) => a * 10 + b;
        o[0] = digits(i + 1, i++) * 100 + digits(i, i++);
    }

    // The same temporaries without a sequence
    [GpuKernel]
    public static void DelegateWithInParameterTakesValueKernel(int[] o, int x)
    {
        int i = x;
        SequencedArgumentInDelegate digits = static (in int a, int b) => a * 10 + b;
        o[0] = digits(i + 1, 3) * 100 + digits(7, i);
    }

    [GpuKernel]
    public static void DelegateWithRefReadonlyParameterKernel(int[] o, int x)
    {
        int i = x;
        SequencedArgumentRefReadonlyDelegate digits = static (ref readonly int a, int b) => a * 10 + b;
        o[0] = digits(in i, i++);
    }

    [GpuKernel]
    public static void ConditionalKernel(int[] o, int x)
    {
        int i = x;
        o[0] = DigitsIn(x > 0 ? i : 3, i++);
    }

    [GpuKernel]
    public static void ConstructorKernel(int[] o, int x)
    {
        int i = x;
        var created = new SequencedArgumentCreated(second: i++, first: i);
        o[0] = created.First * 10 + created.Second;
    }

    [GpuKernel]
    public static void RecordKernel(int[] o, int x)
    {
        int i = x;
        var created = new SequencedArgumentRecord(Second: i++, First: i);
        o[0] = created.First * 10 + created.Second;
    }

    [GpuDeviceFunction]
    private static int Store(int a, out int result, int b)
    {
        result = a * 10 + b;
        return result;
    }

    [GpuKernel]
    public static void OutVariableKernel(int[] o, int x)
    {
        int i = x;
        int returned = Store(i++, out int result, i);
        o[0] = returned == result ? result : -1;
    }

    [GpuDeviceFunction]
    private static int DigitsOfBytes(byte a, SequencedArgumentMode mode, int b) => a * 100 + (int)mode * 10 + b;

    // (byte)i is truncated and the enum is converted before i++ runs
    [GpuKernel]
    public static void NarrowKernel(int[] o, int x)
    {
        int i = x;
        o[0] = DigitsOfBytes((byte)(i + 256), (SequencedArgumentMode)(i - 1), i++);
    }
}

public delegate int SequencedArgumentInDelegate(in int a, int b);

public delegate int SequencedArgumentRefReadonlyDelegate(ref readonly int a, int b);

public struct SequencedArgumentPair
{
    public int X;

    public int Property { get; set; }
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct SequencedArgumentPacked
{
    public byte Head;

    public int Property { get; set; }
}

// At an odd offset of SequencedArgumentUnaligned
public partial struct SequencedArgumentInner
{
    public int Y;

    [GpuDeviceFunction]
    public int AddAfterAssign(in int value, ref int variable)
    {
        variable = 9;
        Y += value * 10 + variable;
        return Y;
    }

    [GpuDeviceFunction]
    public int AddNullableAfterAssign(in int? value, ref int? variable)
    {
        variable = 9;
        Y += value.GetValueOrDefault() * 10 + variable.GetValueOrDefault();
        return Y;
    }

    // A getter that changes its receiver
    public int Next
    {
        get
        {
            Y += 1;
            return Y;
        }
    }
}

public struct SequencedArgumentCounter
{
    public int Count;

    public SequencedArgumentPair Next
    {
        get
        {
            Count += 1;
            return new SequencedArgumentPair { X = Count };
        }
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct SequencedArgumentUnaligned
{
    public byte Head;
    public SequencedArgumentInner Inner;
}

public struct SequencedArgumentFieldKeyword
{
    public int Result;

    public int Property
    {
        get;
        set
        {
            field = value;
            var packed = new SequencedArgumentUnaligned();
            packed.Inner.Y = 1;
            Result = packed.Inner.AddAfterAssign(in field, ref field);
        }
    }
}

public struct SequencedArgumentCreated
{
    public int First;
    public int Second;

    public SequencedArgumentCreated(int first, int second)
    {
        First = first;
        Second = second;
    }
}

public record struct SequencedArgumentRecord(int First, int Second);

[InlineArray(2)]
public struct SequencedArgumentCells
{
    private int _element;
}

public struct SequencedArgumentCellHolder
{
    public SequencedArgumentCells Cells { get; set; }
}

public enum SequencedArgumentMode
{
    None,
    One,
    Two
}
