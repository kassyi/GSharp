#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Kernels that assign an array a struct argument holds: to a <c>ref</c> / <c>out</c> array parameter, or to an array
/// field of a struct the caller sees afterwards (a <c>ref</c> struct, or an element of an array of structs). Every
/// kernel runs on one thread.
/// </summary>
public static partial class StructHeldArrayDifferentialKernels
{
    /// <summary>Assigns an array that a struct inside a struct argument holds.</summary>
    [GpuKernel]
    public static void AssignNestedHeldKernel(ref int[] a, HeldArrayOuter outer)
    {
        a = outer.Inner.Items;
    }

    /// <summary>Assigns the array that element 1 of an array of structs holds.</summary>
    [GpuKernel]
    public static void AssignElementHeldKernel(ref int[] a, HeldArrayPair[] pairs)
    {
        a = pairs[1].Items;
    }

    /// <summary>Assigns elements 1 and 2 of an array that a struct argument holds, as a span.</summary>
    [GpuKernel]
    public static void AssignHeldSliceKernel(ref Span<int> a, HeldArrayPair pair)
    {
        a = pair.Items.AsSpan(1, 2);
    }

    /// <summary>Assigns elements 1 and 2 of an array that a struct argument holds, as a segment.</summary>
    [GpuKernel]
    public static void AssignHeldSegmentKernel(ref ArraySegment<int> a, HeldArrayPair pair)
    {
        ArraySegment<int> whole = pair.Items;
        a = whole.Slice(1, 2);
    }

    /// <summary>The <c>out</c> parameter gets the second array the struct holds.</summary>
    [GpuKernel]
    public static void PickHeldKernel(HeldArrayPair pair, out int[] picked)
    {
        picked = pair.Other;
    }

    /// <summary>Assigns <paramref name="other"/> to the field.</summary>
    [GpuKernel]
    public static void AssignFieldKernel(ref HeldArrayPair pair, int[] other)
    {
        pair.Items = other;
    }

    /// <summary>Writes the field's array, assigns <paramref name="other"/> to the field, then writes it again.</summary>
    [GpuKernel]
    public static void WriteThenAssignFieldKernel(ref HeldArrayPair pair, int[] other)
    {
        pair.Items[0] = 7;
        pair.Items = other;
        pair.Items[0] = 8;
    }

    /// <summary>Swaps the two fields, then adds 10 to element 0 of the first and 20 to element 0 of the second.</summary>
    [GpuKernel]
    public static void SwapFieldsKernel(ref HeldArrayPair pair)
    {
        int[] items = pair.Items;
        pair.Items = pair.Other;
        pair.Other = items;
        pair.Items[0] += 10;
        pair.Other[0] += 20;
    }

    /// <summary>Assigns to the field an array that another struct argument holds.</summary>
    [GpuKernel]
    public static void AssignFieldFromStructKernel(ref HeldArrayPair pair, HeldArrayPair source)
    {
        pair.Items = source.Other;
    }

    /// <summary>Assigns <paramref name="other"/> to a field of a struct inside the struct.</summary>
    [GpuKernel]
    public static void AssignNestedFieldKernel(ref HeldArrayOuter outer, int[] other)
    {
        outer.Inner.Items = other;
    }

    /// <summary>Assigns <paramref name="other"/> to the field of element 0 of an array of structs.</summary>
    [GpuKernel]
    public static void AssignElementFieldKernel(HeldArrayPair[] pairs, int[] other)
    {
        pairs[0].Items = other;
    }

    /// <summary>Writes through the held array of structs, then assigns <paramref name="other"/> to the field.</summary>
    [GpuKernel]
    public static void AssignConvertedFieldKernel(ref HeldPairList list, HeldArrayPair[] other)
    {
        list.Pairs[0].Items[0] = 5;
        list.Pairs = other;
    }

    /// <summary>Assigns <paramref name="other"/> to the field of a struct passed by value and reads it back.</summary>
    [GpuKernel]
    public static void AssignByValueFieldKernel(HeldArrayPair pair, int[] other, int[] o)
    {
        pair.Items = other;
        o[0] = pair.Items[0];
    }

    /// <summary>
    /// Assigns <paramref name="other"/> to the field, then reads <paramref name="items"/>, which is the field when the
    /// caller passes <c>ref pair.Items</c>.
    /// </summary>
    [GpuKernel]
    public static void AssignFieldReadItemsKernel(ref HeldArrayPair pair, ref int[] items, int[] other, int[] o)
    {
        pair.Items = other;
        o[0] = items[0];
    }

    /// <summary>
    /// Assigns <paramref name="other"/> to <paramref name="items"/>, then reads the field, which is
    /// <paramref name="items"/> when the caller passes <c>ref pair.Items</c>.
    /// </summary>
    [GpuKernel]
    public static void AssignItemsReadFieldKernel(ref HeldArrayPair pair, ref int[] items, int[] other, int[] o)
    {
        items = other;
        o[0] = pair.Items[0];
    }

    /// <summary>Assigns <paramref name="other"/> to the field of a struct inside the struct, then reads <paramref name="items"/>.</summary>
    [GpuKernel]
    public static void AssignNestedFieldReadItemsKernel(ref HeldArrayOuter outer, ref int[] items, int[] other,
        int[] o)
    {
        outer.Inner.Items = other;
        o[0] = items[0];
    }

    /// <summary>Assigns the array that a <c>Nullable</c> struct argument holds.</summary>
    [GpuKernel]
    public static void AssignNullableHeldKernel(ref int[] a, HeldArrayPair? pair)
    {
        a = pair.GetValueOrDefault().Items;
    }

    /// <summary>Assigns <paramref name="other"/> to the field of the value of a <c>Nullable</c> struct.</summary>
    [GpuKernel]
    public static void AssignNullableFieldKernel(ref HeldArrayPair? pair, int[] other)
    {
        HeldArrayPair value = pair.GetValueOrDefault();
        value.Items = other;
        pair = value;
    }

    /// <summary>
    /// Writes through the first field, assigns <paramref name="other"/> to it, then writes through the second field,
    /// which the caller sets to the same array.
    /// </summary>
    [GpuKernel]
    public static void AssignOneOfTwoHoldersKernel(ref HeldArrayPair pair, int[] other)
    {
        pair.Items[0] = 3;
        pair.Items = other;
        pair.Other[0] += 4;
    }

    /// <summary>
    /// Through a span that the caller makes over <paramref name="pairs"/> (one memory, which the CPU converts as one
    /// group): assigns <paramref name="other"/> to the field of element 0, and to the field of element 1 the other
    /// array element 1 holds.
    /// </summary>
    [GpuKernel]
    public static void AssignFieldThroughSpanKernel(HeldArrayPair[] pairs, Span<HeldArrayPair> view, int[] other)
    {
        view[0].Items = other;
        view[1].Items = view[1].Other;
    }

    /// <summary>
    /// Assigns <paramref name="other"/> to the field of the first struct, then reads <paramref name="items"/>: the caller
    /// passes one variable for both structs (a group of overlapping arguments) and its field for
    /// <paramref name="items"/>.
    /// </summary>
    [GpuKernel]
    public static void AssignFieldOfGroupReadItemsKernel(ref HeldArrayPair first, ref HeldArrayPair second,
        ref int[] items, int[] other, int[] o)
    {
        first.Items = other;
        o[0] = items[0];
        o[1] = second.Items[0];
    }

    /// <summary>Assigns <paramref name="other"/> to a field of an element through the second of two fields.</summary>
    [GpuKernel]
    public static void AssignThroughSecondTwinKernel(ref HeldPairTwins twins, int[] other)
    {
        twins.Right[0].Items = other;
    }

    /// <summary>
    /// Assigns the <c>[In]</c> argument to a field of an element of the first of two fields that hold one array, then
    /// writes through it.
    /// </summary>
    [GpuKernel]
    public static void AssignInArgumentThroughTwinKernel(ref HeldPairTwins twins, [In] int[] source)
    {
        twins.Left[0].Items = source;
        twins.Left[0].Items[0] = 7;
    }

    /// <summary>
    /// Assigns <paramref name="other"/> to the <c>out</c> parameter, then reads the <c>ref</c> one: the caller passes the
    /// field of <paramref name="holder"/> for both.
    /// </summary>
    [GpuKernel]
    public static void OutAndRefOfOneFieldKernel(out int[] write, ref int[] read, ref HeldArrayPair holder,
        int[] other, int[] o)
    {
        write = other;
        o[0] = read[0];
    }

    /// <summary>
    /// Assigns <paramref name="other"/> to the <c>out</c> parameter and writes an element of <paramref name="other"/> and
    /// of the struct's other field: the caller's <c>out</c> variable held one of the launch's arrays before the call.
    /// </summary>
    [GpuKernel]
    public static void OutOverALaunchArrayKernel(out int[] write, ref int[] read, ref HeldArrayPair holder,
        int[] other, int[] o)
    {
        write = other;
        other[0] = 5;
        holder.Other[0] = 6;
        o[0] = read[0];
    }

    /// <summary>Assigns the <c>ref</c> array parameter to the field.</summary>
    [GpuKernel]
    public static void AssignFieldFromRefParameterKernel(ref HeldArrayPair pair, ref int[] a)
    {
        pair.Items = a;
    }

    /// <summary>Assigns the <c>in</c> array parameter to the field.</summary>
    [GpuKernel]
    public static void AssignFieldFromInParameterKernel(ref HeldArrayPair pair, in int[] a)
    {
        pair.Items = a;
    }

    /// <summary>Assigns <paramref name="other"/> to the field, then every thread stops when <paramref name="fail"/> is not 0.</summary>
    [GpuKernel]
    public static void AssignFieldThenStopKernel(ref HeldArrayPair pair, int[] other, int fail)
    {
        pair.Items = other;
        if (fail != 0)
        {
            throw new InvalidOperationException("assigned, then stopped");
        }
    }
    /// <summary>
    /// Reads the field of <paramref name="holder"/>, then assigns <paramref name="other"/> to the <c>out</c> parameter:
    /// the caller passes the field for it.
    /// </summary>
    [GpuKernel]
    public static void OutOnlyOfFieldKernel(ref HeldArrayPair holder, out int[] write, int[] other, int[] o)
    {
        o[0] = holder.Items[0];
        write = other;
    }

    /// <summary>
    /// Assigns <paramref name="items"/> to <paramref name="result"/>, then another array to the field: the caller passes
    /// the field for <paramref name="items"/>.
    /// </summary>
    [GpuKernel]
    public static void ResultFromFieldThenAssignKernel(ref HeldArrayPair holder, ref int[] items, ref int[] result)
    {
        result = items;
        holder.Items = holder.Other;
    }

    /// <summary>
    /// Assigns the <c>[In]</c> array of converted elements to a field of an element of the first of two fields that hold
    /// one array, then writes an element through it.
    /// </summary>
    [GpuKernel]
    public static void AssignInLeavesThroughTwinKernel(ref HeldBagTwins twins, [In] HeldLeaf[] source)
    {
        twins.Left[0].Items = source;
        twins.Left[0].Items[0].Tag = 7;
    }

    /// <summary>
    /// Assigns the <c>[In]</c> array of converted elements to a field of an element of an array that both a field of
    /// <paramref name="holder"/> and the argument <paramref name="bags"/> are, then writes an element through it.
    /// </summary>
    [GpuKernel]
    public static void AssignInLeavesThroughArgumentAndFieldKernel(ref HeldBagHolder holder, HeldBag[] bags,
        [In] HeldLeaf[] source)
    {
        holder.Bags[0].Items = source;
        holder.Bags[0].Items[0].Tag = 7;
    }

    /// <summary>
    /// Assigns <paramref name="replacement"/> through one <c>ref</c> parameter and reads the other: the caller passes the
    /// field of <paramref name="holder"/>, which the kernel never writes itself, for both.
    /// </summary>
    [GpuKernel]
    public static void ReadAndWriteOfOneFieldKernel(ref int[] read, ref int[] write, ref HeldArrayPair holder,
        int[] replacement, int[] o)
    {
        write = replacement;
        o[0] = read[0];
    }

    /// <summary>Assigns the field through a method of the struct, then reads <paramref name="read"/>.</summary>
    [GpuKernel]
    public static void AssignFieldByMethodKernel(ref HeldMethodPair holder, ref int[] read, int[] other, int[] o)
    {
        holder.Replace(other);
        o[0] = read[0];
    }

    /// <summary>Assigns the field through a <c>ref</c> argument with <c>!</c>, then reads <paramref name="read"/>.</summary>
    [GpuKernel]
    public static void AssignFieldBySuppressedRefKernel(ref HeldArrayPair holder, ref int[] read, int[] other, int[] o)
    {
        Store(ref holder.Items!, other);
        o[0] = read[0];
    }

    /// <summary>
    /// Assigns an array that <paramref name="other"/> holds to the field of a struct passed by value, beside a
    /// <c>ref</c> struct that makes the launch resolve held arrays, and writes through the field.
    /// </summary>
    [GpuKernel]
    public static void AssignByValueFieldBesideRefKernel(HeldArrayPair pair, ref HeldArrayPair other, int[] o)
    {
        pair.Items = other.Other;
        pair.Items[0] = 7;
        o[0] = pair.Items.Length;
    }

    /// <summary>
    /// Assigns <paramref name="other"/> to the field of converted elements of a struct passed by value and writes an
    /// element through it.
    /// </summary>
    [GpuKernel]
    public static void ReplaceBagItemsByValueKernel(HeldBag bag, HeldLeaf[] other, int[] o)
    {
        bag.Items = other;
        bag.Items[0].Tag = 5;
        o[0] = bag.Items.Length;
    }

    /// <summary>
    /// Assigns <paramref name="other"/> to the field of converted elements without arrays of a struct passed by value
    /// and writes an element through it.
    /// </summary>
    [GpuKernel]
    public static void ReplaceConvertedItemsByValueKernel(ConvertedBag bag, ConvertedLeaf[] other, int[] o)
    {
        bag.Items = other;
        bag.Items[0].Tag = 5;
        o[0] = bag.Items.Length;
    }

    /// <summary>
    /// Assigns <paramref name="source"/> to the field, which <paramref name="items"/> is when the caller passes
    /// <c>ref holder.Items</c>, then writes an element of <paramref name="source"/>.
    /// </summary>
    [GpuKernel]
    public static void AssignBagItemsThroughAliasKernel(ref HeldBag holder, ref HeldLeaf[] items, HeldLeaf[] source)
    {
        holder.Items = source;
        source[0].Tag = 9;
    }

    /// <summary>
    /// Writes through <paramref name="items"/>, the field when the caller passes <c>ref holder.Items</c>, assigns
    /// <paramref name="source"/> to the field, then writes through <paramref name="source"/>.
    /// </summary>
    [GpuKernel]
    public static void WriteItemsThenAssignFieldKernel(ref HeldArrayPair holder, ref int[] items, int[] source)
    {
        items[0] = 9;
        holder.Items = source;
        source[0] = 7;
    }

    /// <summary>Writes an element of <paramref name="leaves"/>, which the caller may also put in the struct's field.</summary>
    [GpuKernel]
    public static void WriteArgumentTagKernel(HeldBag bag, HeldLeaf[] leaves)
    {
        leaves[0].Tag = 7;
    }

    /// <summary>Writes an element through the struct's field, which the caller may also pass as <paramref name="leaves"/>.</summary>
    [GpuKernel]
    public static void WriteFieldTagKernel(HeldBag bag, HeldLeaf[] leaves)
    {
        bag.Items[0].Tag = 7;
    }

    /// <summary>Writes an element of the array the value holds, then sets the <c>Nullable</c> struct to null.</summary>
    [GpuKernel]
    public static void ClearNullablePairKernel(ref HeldArrayPair? pair)
    {
        pair.GetValueOrDefault().Items[0] = 5;
        pair = null;
    }

    /// <summary>Writes an element of the converted array the value holds, then sets the <c>Nullable</c> struct to null.</summary>
    [GpuKernel]
    public static void ClearNullableBagKernel(ref HeldBag? bag)
    {
        bag.GetValueOrDefault().Items[0].Tag = 5;
        bag = null;
    }

    /// <summary>Writes an element of the array the value holds, then gives the <c>Nullable</c> a new value.</summary>
    [GpuKernel]
    public static void ReplaceNullablePairKernel(ref HeldArrayPair? pair, int[] source)
    {
        pair.GetValueOrDefault().Items[0] = 5;
        pair = new HeldArrayPair { Items = source, Other = source };
    }

    /// <summary>Writes an element of the converted array the value holds, then gives the <c>Nullable</c> a new value.</summary>
    [GpuKernel]
    public static void ReplaceNullableBagKernel(ref HeldBag? bag, HeldLeaf[] source)
    {
        bag.GetValueOrDefault().Items[0].Tag = 5;
        bag = new HeldBag { Items = source };
    }

    /// <summary>Gives a <c>Nullable</c> without a value one that holds an argument.</summary>
    [GpuKernel]
    public static void GiveNullablePairKernel(ref HeldArrayPair? pair, int[] source)
    {
        source[0] = 4;
        pair = new HeldArrayPair { Items = source, Other = source };
    }

    /// <summary>Gives a <c>Nullable</c> without a value one that holds a converted argument.</summary>
    [GpuKernel]
    public static void GiveNullableBagKernel(ref HeldBag? bag, HeldLeaf[] source)
    {
        source[0].Tag = 4;
        bag = new HeldBag { Items = source };
    }

    /// <summary>Writes an element through the array argument, which an element of <paramref name="bags"/> may hold.</summary>
    [GpuKernel]
    public static void WriteArgumentTagBesideBagsKernel(HeldBag[] bags, HeldLeaf[] leaves)
    {
        leaves[0].Tag = 7;
    }

    /// <summary>Writes an element through a field of an element of <paramref name="bags"/>.</summary>
    [GpuKernel]
    public static void WriteBagsTagKernel(HeldBag[] bags, HeldLeaf[] leaves)
    {
        bags[0].Items[0].Tag = 7;
    }

    /// <summary>Writes an element through the array argument, which the <c>Nullable</c> struct's value may hold.</summary>
    [GpuKernel]
    public static void WriteArgumentTagBesideNullableKernel(ref HeldBag? bag, HeldLeaf[] leaves)
    {
        leaves[0].Tag = 7;
    }

    /// <summary>Writes an element through the <c>Nullable</c> struct's value, beside the array argument.</summary>
    [GpuKernel]
    public static void WriteNullableTagKernel(ref HeldBag? bag, HeldLeaf[] leaves)
    {
        bag.GetValueOrDefault().Items[0].Tag = 7;
    }

    /// <summary>
    /// Writes an element through the <c>Nullable</c> struct's value (<paramref name="which"/> 0), the first array (1) or
    /// the second (2), when all three may hold one array.
    /// </summary>
    [GpuKernel]
    public static void WriteTagBesideNullableAndTwoArraysKernel(ref HeldBag? bag, HeldLeaf[] first, HeldLeaf[] second,
        int which)
    {
        if (which == 0)
        {
            bag.GetValueOrDefault().Items[0].Tag = 7;
        }
        else if (which == 1)
        {
            first[0].Tag = 7;
        }
        else
        {
            second[0].Tag = 7;
        }
    }

    /// <summary>Gives <paramref name="picked"/> the array of converted elements that the struct holds.</summary>
    [GpuKernel]
    public static void PickHeldLeavesKernel(HeldBag bag, out HeldLeaf[] picked)
    {
        picked = bag.Items;
    }

    /// <summary>Writes an element through a field of an element of <paramref name="bags"/>, beside an optional array.</summary>
    [GpuKernel]
    public static void WriteBagsTagBesideOptionalKernel(HeldBag[] bags, HeldLeaf[]? spare)
    {
        bags[0].Items[0].Tag = 7;
    }

    /// <summary>
    /// Writes an element through a field of an element of the span (<paramref name="which"/> 0) or through the array
    /// argument (1), when the span, the array of structs and the array argument may hold one array.
    /// </summary>
    [GpuKernel]
    public static void WriteTagThroughSpanOrArgumentKernel(HeldBag[] bags, Span<HeldBag> view, HeldLeaf[] leaves,
        int which)
    {
        if (which == 0)
        {
            view[0].Items[0].Tag = 7;
        }
        else
        {
            leaves[0].Tag = 7;
        }
    }

    /// <summary>
    /// Writes an element through the field of <paramref name="first"/> (<paramref name="which"/> 0) or through the array
    /// argument (1), when the caller passes one struct twice and its field as the argument.
    /// </summary>
    [GpuKernel]
    public static void WriteTagThroughTwinOrArgumentKernel(ref HeldBag first, ref HeldBag second, HeldLeaf[] leaves,
        int which)
    {
        if (which == 0)
        {
            first.Items[0].Tag = 7;
        }
        else
        {
            leaves[0].Tag = 7;
        }
    }

    /// <summary>Writes an element of an <c>[Out]</c> array of converted elements without arrays, which the struct may hold.</summary>
    [GpuKernel]
    public static void WriteOutConvertedTagKernel(ref ConvertedBag bag, [Out] ConvertedLeaf[] leaves)
    {
        leaves[0].Tag = 7;
    }

    /// <summary>The same, with the <c>[Out]</c> array before the struct.</summary>
    [GpuKernel]
    public static void WriteOutConvertedTagFirstKernel([Out] ConvertedLeaf[] leaves, ref ConvertedBag bag)
    {
        leaves[0].Tag = 7;
    }

    /// <summary>Reverses the order of the <c>Items</c> fields across the pairs, then adds the index to element 0 of each.</summary>
    [GpuKernel]
    public static void ReverseItemsKernel(HeldArrayPair[] pairs)
    {
        int n = pairs.Length;
        for (int i = 0; i < n / 2; i++)
        {
            int[] items = pairs[i].Items;
            pairs[i].Items = pairs[n - 1 - i].Items;
            pairs[n - 1 - i].Items = items;
        }

        for (int i = 0; i < n; i++)
        {
            pairs[i].Items[0] += i;
        }
    }

    /// <summary>
    /// Reverses the order of the converted <c>Items</c> fields across the bags, then tags element 0 of each that has one.
    /// </summary>
    [GpuKernel]
    public static void ReverseBagItemsKernel(HeldBag[] bags)
    {
        int n = bags.Length;
        for (int i = 0; i < n / 2; i++)
        {
            HeldLeaf[] items = bags[i].Items;
            bags[i].Items = bags[n - 1 - i].Items;
            bags[n - 1 - i].Items = items;
        }

        for (int i = 0; i < n; i++)
        {
            if (bags[i].Items.Length > 0)
            {
                bags[i].Items[0].Tag = 100 + i;
            }
        }
    }

    /// <summary>Swaps the converted <c>Items</c> fields of two bags.</summary>
    [GpuKernel]
    public static void SwapBagItemsKernel(ref HeldBag first, ref HeldBag second)
    {
        HeldLeaf[] items = first.Items;
        first.Items = second.Items;
        second.Items = items;
    }

    /// <summary>Assigns <paramref name="value"/> to <paramref name="target"/>.</summary>
    [GpuDeviceFunction]
    private static void Store(ref int[] target, int[] value)
    {
        target = value;
    }
}

/// <summary>A struct argument that holds two arrays.</summary>
public struct HeldArrayPair
{
    public int[] Items;
    public int[] Other;
}

/// <summary>A struct that holds a <see cref="HeldArrayPair"/> and an array of another element type.</summary>
public struct HeldArrayOuter
{
    public float[] Floats;
    public HeldArrayPair Inner;
}

/// <summary>A struct that holds an array of structs that hold arrays (elements the launchers convert).</summary>
public struct HeldPairList
{
    public HeldArrayPair[] Pairs;
}

/// <summary>A struct with two fields of one array-of-structs type, which the caller may set to one array.</summary>
public struct HeldPairTwins
{
    public HeldArrayPair[] Left;
    public HeldArrayPair[] Right;
}

/// <summary>A converted element: a value and an array.</summary>
public struct HeldLeaf
{
    public int Tag;
    public int[] Extra;
}

/// <summary>A struct that holds an array of converted elements.</summary>
public struct HeldBag
{
    public HeldLeaf[] Items;
}

/// <summary>An element whose layout the host chooses (auto layout), so it is converted, and that holds no array.</summary>
[StructLayout(LayoutKind.Auto)]
public struct ConvertedLeaf
{
    public byte Small;
    public int Tag;
}

/// <summary>A struct that holds an array of converted elements without arrays.</summary>
public struct ConvertedBag
{
    public ConvertedLeaf[] Items;
}

/// <summary>A struct with two fields of one array type of <see cref="HeldBag"/>, which the caller may set to one array.</summary>
public struct HeldBagTwins
{
    public HeldBag[] Left;
    public HeldBag[] Right;
}

/// <summary>A struct that holds an array of <see cref="HeldBag"/>.</summary>
public struct HeldBagHolder
{
    public HeldBag[] Bags;
}

/// <summary>A struct whose method assigns its array field.</summary>
public partial struct HeldMethodPair
{
    public int[] Items;

    /// <summary>Assigns <paramref name="replacement"/> to <see cref="Items"/>.</summary>
    [GpuDeviceFunction]
    public void Replace(int[] replacement)
    {
        Items = replacement;
    }
}
