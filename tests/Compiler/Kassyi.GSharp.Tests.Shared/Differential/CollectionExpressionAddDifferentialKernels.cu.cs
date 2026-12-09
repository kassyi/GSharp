#nullable enable
using System.Collections;
using System.Collections.Generic;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for collection expressions whose target is a struct with <c>Add</c> in GPU code (#1984): C#
/// creates the struct, evaluates each element and calls the <c>Add</c> it binds, in the written order.
/// </summary>
public static partial class CollectionExpressionAddDifferentialKernels
{
    public static readonly string[] Columns =
    [
        "single", "issue_form", "order_log", "counter", "empty_default", "empty_ctor", "ctor_with_element",
        "by_value_this", "overloads", "user_conversion", "nested", "argument", "returned", "assigned", "member",
        "conditional", "spread_array", "spread_span", "spread_empty", "initializer_instance",
        "only_through_collection", "nullable_target", "spread_user_conversion", "spread_user_conversion_log",
        "spread_in_param", "spread_short_items",
    ];

    public static readonly string[] AcrossBarrierColumns = ["live_sum", "live_log"];

    public static readonly string[] SuspendingColumns = ["plain_sum", "plain_log"];

    [GpuKernel]
    public static void CollectionExpressionAddKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= xs.Length) return;
        int x = xs[tid] & 0xFF;
        int k = 0;
        int o = tid * 26;

        CollectionExpressionAddAcc single = [x];
        CollectionExpressionAddAcc issue = [x - 16, 3, 4];
        CollectionExpressionAddAcc order = [k++ + x, (k++ * 2) + x];
        CollectionExpressionAddAcc empty = [];
        CollectionExpressionAddCtorBag emptyCtor = [];
        CollectionExpressionAddCtorBag ctorWithElement = [x];
        CollectionExpressionAddValueBag byValue = [x, 2];
        CollectionExpressionAddExtBag overloads = [x, 0.5];
        CollectionExpressionAddExtBag conversion = [MetersOf(x)];
        CollectionExpressionAddOuter nested = [[x, 1], [2]];
        CollectionExpressionAddAcc assigned;
        assigned = [x, 1];
        var member = new CollectionExpressionAddHolder { Inner = [x, 7] };
        CollectionExpressionAddAcc conditional = xs.Length > 0 ? [x] : [2];

        r[o + 0] = single.Sum;
        r[o + 1] = issue.Sum;
        r[o + 2] = order.Log;
        r[o + 3] = k;
        r[o + 4] = empty.Sum;
        r[o + 5] = emptyCtor.Sum;
        r[o + 6] = ctorWithElement.Sum;
        r[o + 7] = byValue.Sum;
        r[o + 8] = overloads.Sum;
        r[o + 9] = conversion.Sum;
        r[o + 10] = nested.Sum;
        r[o + 11] = Take([x, 9]);
        r[o + 12] = Returned(x).Sum;
        r[o + 13] = assigned.Sum;
        r[o + 14] = member.Inner.Sum;
        r[o + 15] = conditional.Sum;

        int[] local = [x, 2, 3];
        Span<int> window = local;
        Span<int> none = default;
        CollectionExpressionAddAcc spreadArray = [..local, x];
        CollectionExpressionAddAcc spreadSpan = [..window, x];
        CollectionExpressionAddAcc spreadEmpty = [..none, x];
        r[o + 16] = spreadArray.Sum;
        r[o + 17] = spreadSpan.Sum;
        r[o + 18] = spreadEmpty.Sum;

        r[o + 19] = new CollectionExpressionAddAcc { x, 5 }.Sum;
        CollectionExpressionAddOnlyBag only = [x, 1];
        r[o + 20] = only.Sum;
        CollectionExpressionAddAcc? nullable = [x, 1];
        r[o + 21] = nullable.Value.Sum;

        // C# converts each item of a spread to the parameter type of Add: a user-defined, an in-parameter and a numeric
        // conversion
        short[] shorts = [(short)x, 4];
        CollectionExpressionAddWidthBag widths = [..local, x];
        CollectionExpressionAddInBag inBag = [..local, x];
        CollectionExpressionAddAcc narrow = [..shorts, x];
        r[o + 22] = widths.Sum;
        r[o + 23] = widths.Log;
        r[o + 24] = (int)inBag.Sum;
        r[o + 25] = narrow.Sum;
    }

    // Built before a barrier and read after it
    [GpuKernel]
    public static void CollectionExpressionAddAcrossBarrierKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = xs[tid] & 0xFF;
        int o = tid * 2;

        CollectionExpressionAddAcc live = [x, x + 1];
        Gpu.SyncThreads();
        r[o + 0] = live.Sum;
        r[o + 1] = live.Log;
    }

    // The first element is a warp shuffle: the first value C# evaluates after the creation
    [GpuKernel]
    public static void CollectionExpressionAddSuspendingKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = xs[tid] & 0xFF;
        int o = tid * 2;

        CollectionExpressionAddAcc plain = [ShuffleElement(x), 7];
        r[o + 0] = plain.Sum;
        r[o + 1] = plain.Log;
    }

    [GpuDeviceFunction]
    public static int Take(CollectionExpressionAddAcc acc) => acc.Sum;

    [GpuDeviceFunction]
    public static CollectionExpressionAddAcc Returned(int x) => [x, 3];

    [GpuDeviceFunction]
    public static int ShuffleElement(int value) => Warp.ShuffleXorSync(0xFFFFFFFFu, value, 1);

    [GpuDeviceFunction]
    public static CollectionInitializerMeters MetersOf(int value) => new CollectionInitializerMeters { Value = value };
}

// An instance Add: twice the value to Sum, the low four bits to Log, so Log records the order of the calls
public partial struct CollectionExpressionAddAcc : IEnumerable
{
    public int Sum;
    public int Log;

    [GpuDeviceFunction]
    public void Add(int value)
    {
        Sum += value * 2;
        Log = (Log * 16) + (value & 15);
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

// A declared parameterless constructor that C# runs for [] and for [x]
public partial struct CollectionExpressionAddCtorBag : IEnumerable
{
    public int Sum;

    public CollectionExpressionAddCtorBag()
    {
        Sum = 7;
    }

    [GpuDeviceFunction]
    public void Add(int value)
    {
        Sum += value * 2;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

// Add takes this by value: C# adds to a copy, so the collection stays as the constructor made it
public partial struct CollectionExpressionAddValueBag : IEnumerable
{
    public int Sum;

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public partial struct CollectionExpressionAddExtBag : IEnumerable
{
    public int Sum;

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

// Collects collections: the iteration type is the element type of a nested collection expression
public partial struct CollectionExpressionAddOuter : IEnumerable<CollectionExpressionAddAcc>
{
    public int Sum;

    [GpuDeviceFunction]
    public void Add(CollectionExpressionAddAcc inner)
    {
        Sum += inner.Sum + 1;
    }

    public IEnumerator<CollectionExpressionAddAcc> GetEnumerator() => throw new System.NotSupportedException();

    IEnumerator IEnumerable.GetEnumerator() => throw new System.NotSupportedException();
}

public partial struct CollectionExpressionAddHolder
{
    public CollectionExpressionAddAcc Inner;
}

// Its Add is called from a collection expression only
public partial struct CollectionExpressionAddOnlyBag : IEnumerable
{
    public int Sum;

    [GpuDeviceFunction]
    public void Add(int value)
    {
        Sum += value + 11;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

public static partial class CollectionExpressionAddBagExtensions
{
    [GpuDeviceFunction]
    public static void Add(this CollectionExpressionAddValueBag bag, int value)
    {
        bag.Sum += value;
    }

    [GpuDeviceFunction]
    public static void Add(this ref CollectionExpressionAddExtBag bag, int value)
    {
        bag.Sum += value;
    }

    // An int element binds to Add(int), the better conversion
    [GpuDeviceFunction]
    public static void Add(this ref CollectionExpressionAddExtBag bag, double value)
    {
        bag.Sum += (int)(value * 4);
    }
}

// A struct that an int converts to: the items of a spread over an int array reach Add through this operator
public partial struct CollectionExpressionAddWidth
{
    public int Value;

    public static implicit operator CollectionExpressionAddWidth(int value) =>
        new CollectionExpressionAddWidth { Value = (value * 3) + 1 };
}

public partial struct CollectionExpressionAddWidthBag : IEnumerable
{
    public int Sum;
    public int Log;

    [GpuDeviceFunction]
    public void Add(CollectionExpressionAddWidth width)
    {
        Sum += width.Value;
        Log = (Log * 16) + (width.Value & 15);
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}

// Add takes its argument by in: the items of an int array are converted to long and passed by reference
public partial struct CollectionExpressionAddInBag : IEnumerable
{
    public long Sum;

    [GpuDeviceFunction]
    public void Add(in long value)
    {
        Sum += value * 2;
    }

    public IEnumerator GetEnumerator() => throw new System.NotSupportedException();
}
