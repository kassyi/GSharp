#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A struct with a field and a property over it, at the end of the chains of
/// <see cref="ConditionalAccessBindingKernels"/>.
/// </summary>
public struct BindingInner
{
    public int Raw;

    public int Stored
    {
        get => Raw;
        set => Raw = value;
    }
}

/// <summary>An element of the arrays of <see cref="ConditionalAccessBindingKernels"/>.</summary>
public struct BindingOuter
{
    public int Tag;
    public BindingInner Cell;
}

/// <summary>A struct that holds arrays, read through a <c>Nullable&lt;T&gt;</c> of it.</summary>
public struct BindingHolder
{
    public int[]? Items;
    public BindingOuter[]? Cells;
}

/// <summary>A struct that holds a nullable struct, for an access behind an access.</summary>
public struct BindingNest
{
    public BindingHolder? H;
    public BindingHolder Plain;
}

/// <summary>
/// Differential kernels for the null-conditional access whose <c>WhenNotNull</c> is an element of an array, a field or
/// a property of one: <c>q?.Items[1]</c>, <c>q?[t].Cell.Raw</c> and the same as the target of an assignment. The
/// managed copy reports such a location to the race detector, which the binding of the access cannot stand in.
/// </summary>
public static partial class ConditionalAccessBindingKernels
{
    /// <summary>The columns of <see cref="ReadKernel"/>.</summary>
    public static readonly string[] ReadColumns = ["items", "cells_raw", "cells_stored", "cells_tag", "nested"];

    /// <summary>The columns of <see cref="WriteKernel"/>.</summary>
    public static readonly string[] WriteColumns = ["stored", "tag", "assigned_value", "compound_tag"];

    /// <summary>The columns of <see cref="ElementKernel"/>.</summary>
    public static readonly string[] ElementColumns = ["read", "after_write", "after_add", "after_divide"];

    /// <summary>The columns of <see cref="EvaluationOnceKernel"/>.</summary>
    public static readonly string[] EvaluationColumns =
        ["value", "receiver_evaluations", "index_evaluations", "store_index_evaluations"];

    /// <summary>The columns of <see cref="StatementFormsKernel"/>.</summary>
    public static readonly string[] StatementColumns = ["arrow_body", "for_increment"];

    [GpuDeviceFunction]
    private static void ArrowAssign(BindingOuter[]? items, int t) => items?[t].Tag = 9;

    // Reads that end in an element, a field or a property behind a binding. The receiver is null on the rows whose input
    // is even
    [GpuKernel]
    public static void ReadKernel(int[] a, BindingHolder holder, BindingNest nest, BindingNest bare, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        BindingHolder? q = (a[t] & 1) == 0 ? null : holder;
        BindingNest? w = (a[t] & 2) == 0 ? null : (a[t] & 4) == 0 ? bare : nest;
        int col = t * 5;
        dst[col + 0] = q?.Items[1] ?? -5;
        dst[col + 1] = q?.Cells[1].Cell.Raw ?? -5;
        dst[col + 2] = q?.Cells[1].Cell.Stored ?? -6;
        dst[col + 3] = q?.Cells[1].Tag ?? -7;
        dst[col + 4] = w?.H?.Items[1] ?? -8;
    }

    // Assignments whose target is a property, a field or an element behind a binding, and one whose value is used
    [GpuKernel]
    public static void WriteKernel(int[] a, BindingOuter[] items, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        BindingOuter[]? q = (a[t] & 1) == 0 ? null : items;
        q?[t].Cell.Stored = 5 + t;
        q?[t].Tag += 3;
        int? assigned = q?[t].Cell.Raw = 7 + t;
        int col = t * 4;
        dst[col + 0] = items[t].Cell.Stored;
        dst[col + 1] = items[t].Tag;
        dst[col + 2] = assigned ?? -1;
        q?[t].Tag *= 2;
        dst[col + 3] = items[t].Tag;
    }

    // The element of an array behind a binding: the plain read and write, which the managed copy leaves as written, and
    // the compound assignments, one of which is a division by a value of an array, which may be -1 as far as the
    // compiler knows (the managed copy divides through a function then)
    [GpuKernel]
    public static void ElementKernel(int[] a, int[] values, int[] divisors, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int[]? q = (a[t] & 1) == 0 ? null : values;
        int col = t * 4;
        dst[col + 0] = q?[t] ?? -1;
        q?[t] = 5 + t;
        dst[col + 1] = values[t];
        q?[t] += 5;
        dst[col + 2] = values[t];
        q?[t] /= divisors[t];
        dst[col + 3] = values[t];
    }

    // The receiver is evaluated once, the index only for a receiver that is not null, in a read and in a store. The
    // counters change in the receiver and in the index, so a second evaluation or an evaluation for a null receiver
    // shows
    [GpuKernel]
    public static void EvaluationOnceKernel(int[] a, BindingHolder holder, BindingOuter[] items, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        BindingHolder? q = (a[t] & 1) == 0 ? null : holder;
        int receiverEvaluations = 0;
        int indexEvaluations = 0;
        int value = (receiverEvaluations++ >= 0 ? q : null)?.Items[(indexEvaluations++ & 0) + 1] ?? -7;
        int storeEvaluations = 0;
        BindingOuter[]? target = (a[t] & 1) == 0 ? null : items;
        (storeEvaluations++ >= 0 ? target : null)?[t + (storeEvaluations++ & 0)].Tag = 40;
        int col = t * 4;
        dst[col + 0] = value;
        dst[col + 1] = receiverEvaluations;
        dst[col + 2] = indexEvaluations;
        dst[col + 3] = storeEvaluations * 100 + items[t].Tag;
    }

    // An assignment behind a binding as the body of a method with an arrow, and in the iterator of a for
    [GpuKernel]
    public static void StatementFormsKernel(int[] a, BindingOuter[] items, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        BindingOuter[]? q = (a[t] & 1) == 0 ? null : items;
        ArrowAssign(q, t);
        int col = t * 2;
        dst[col + 0] = items[t].Tag;
        for (int i = 0; i < 2; i++, q?[t].Tag += 1)
        {
        }

        dst[col + 1] = items[t].Tag;
    }
}
