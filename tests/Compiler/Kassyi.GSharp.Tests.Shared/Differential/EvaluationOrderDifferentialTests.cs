#nullable enable
using System;
using System.Collections.Generic;
using Xunit;
using K = Kassyi.GSharp.Tests.Shared.Differential.EvaluationOrderDifferentialKernels;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// The order in which C# evaluates a target, a value and a check, on the managed, native and CUDA paths. The oracle is
/// the C# of each kernel, and every value is also checked against the number the C# definition gives, written in the
/// comment of its case. A form that may throw two exceptions is told apart by their types.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class EvaluationOrderDifferentialTests
{
    // The first output is the result of the device function, the second the variable a ref parameter names
    private const int Cells = 2;

    // C#: -8 >>> 1 is 0x7FFFFFFC; int.MinValue >>> 1 is 0x40000000
    internal static readonly DifferentialCase s_signedUnsignedShiftAssign = Create(
        nameof(K.SignedUnsignedShiftAssignKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(2147483644, 0).InScalar("x", -8)
            : Scalars(1073741824, 0).InScalar("x", int.MinValue),
        launch: static (b, s) => K.LaunchSignedUnsignedShiftAssignKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the count is masked to five bits, so 33 shifts by 1 and 32 by 0; -1 >>> 31 is 1
    internal static readonly DifferentialCase s_elementUnsignedShiftAssign = Create(
        nameof(K.ElementUnsignedShiftAssignKernel),
        seeds: [0, 1, 2, 3],
        inputs: static seed => seed switch
        {
            0 => Scalars(2147483644, 0).In("a", new[] { -8 }).InScalar("n", 1),
            1 => Scalars(2147483644, 0).In("a", new[] { -8 }).InScalar("n", 33),
            2 => Scalars(1, 0).In("a", new[] { -1 }).InScalar("n", 31),
            _ => Scalars(-8, 0).In("a", new[] { -8 }).InScalar("n", 32),
        },
        launch: static (b, s) => K.LaunchElementUnsignedShiftAssignKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("n"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: d is read (1.0), then (d = 2.0) is 2.0: 1.0 + 2.0 = 3.0; 40.0 + 2.0 = 42.0
    internal static readonly DifferentialCase s_compoundValueWritesTarget = Create(
        nameof(K.CompoundValueWritesTargetKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(3, 0).InScalar("d", 1.0)
            : Scalars(42, 0).InScalar("d", 40.0),
        launch: static (b, s) => K.LaunchCompoundValueWritesTargetKernel(
            b.Get<int>("o"), b.GetScalar<double>("d"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: a[k] is read (1), b[k] = 5 writes the same element, and 1 + 5 is stored: 6 (5 + 5 = 10 if the value ran
    // first); k = 1: 2 + 5 = 7
    internal static readonly DifferentialCase s_aliasedArrays = Create(
        nameof(K.AliasedArraysKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(6, 0).In("a", new[] { 1, 2 }).InScalar("k", 0)
            : Scalars(7, 0).In("a", new[] { 1, 2 }).InScalar("k", 1),
        launch: static (b, s) => K.LaunchAliasedArraysKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("k"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: x is read (3), x++ yields 3 and sets x to 4, and 3 + 3 is stored: 6 (7 if the value ran first); -1 + -1 = -2
    internal static readonly DifferentialCase s_selfIncrementInValue = Create(
        nameof(K.SelfIncrementInValueKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(6, 0).InScalar("x", 3)
            : Scalars(-2, 0).InScalar("x", -1),
        launch: static (b, s) => K.LaunchSelfIncrementInValueKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: a[k] names a[0] before k++ runs, so a[0] = 0 and k = 1: 0 * 100 + 9 * 10 + 1 = 91 (the value first would store
    // to a[1]: 701)
    internal static readonly DifferentialCase s_elementThenIndexWrite = Create(
        nameof(K.ElementThenIndexWriteKernel),
        seeds: [0],
        inputs: static _ => Scalars(91, 0).In("a", new[] { 7, 9 }).InScalar("k", 0),
        launch: static (b, s) => K.LaunchElementThenIndexWriteKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("k"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the same as the int element, with a field of a struct element
    internal static readonly DifferentialCase s_fieldOfElementThenIndexWrite = Create(
        nameof(K.FieldOfElementThenIndexWriteKernel),
        seeds: [0],
        inputs: static _ => Scalars(91, 0).In("a", Holders(7, 9)).InScalar("k", 0),
        launch: static (b, s) => K.LaunchFieldOfElementThenIndexWriteKernel(
            b.Get<int>("o"), b.Get<EvalOrderHolder>("a"), b.GetScalar<int>("k"),
            gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: x is read (3), the count is 1: 3 << 1 = 6 (1 << 1 = 2 if the count ran first); -3 << 1 = -6
    internal static readonly DifferentialCase s_shiftCountWritesTarget = Create(
        nameof(K.ShiftCountWritesTargetKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(6, 0).InScalar("x", 3)
            : Scalars(-6, 0).InScalar("x", -3),
        launch: static (b, s) => K.LaunchShiftCountWritesTargetKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: flag is read (false), (flag = true) is true: false & true = false (true if the value ran first)
    internal static readonly DifferentialCase s_logicalAndAssignWritesTarget = Create(
        nameof(K.LogicalAndAssignWritesTargetKernel),
        seeds: [0],
        inputs: static _ => Scalars(0, 0).InScalar("flag", 0),
        launch: static (b, s) => K.LaunchLogicalAndAssignWritesTargetKernel(
            b.Get<int>("o"), b.GetScalar<int>("flag"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: r++ yields 3 and sets the variable to 4, q reads 4: 3 + 4 = 7 (6 if q read first), and the variable ends at 4;
    // -1: -1 + 0, ends at 0
    internal static readonly DifferentialCase s_refAlias = Create(
        nameof(K.RefAliasKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(7, 4).InScalar("x", 3)
            : Scalars(-1, 0).InScalar("x", -1),
        launch: static (b, s) => K.LaunchRefAliasKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: r is read (1), (a[0] = 5) writes the element r names, and 1 + 5 is stored: 6 (10 if the value ran first);
    // -4 + 5 = 1
    internal static readonly DifferentialCase s_refCompound = Create(
        nameof(K.RefCompoundKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(6, 0).In("a", new[] { 1, 3 })
            : Scalars(1, 0).In("a", new[] { -4, 3 }),
        launch: static (b, s) => K.LaunchRefCompoundKernel(
            b.Get<int>("o"), b.Get<int>("a"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: (x / y) runs before (y / x); both throw the same type, so the case checks the type and the writes only.
    // 0 and 0: the left division throws; 0 and 1: the left is 0, the right throws;
    // 2 and 2: 1 / 1 = 1; 1 and 2: (1 / 2) / (2 / 1) = 0 / 2 = 0
    internal static readonly DifferentialCase s_nestedDivision = Create(
        nameof(K.NestedDivisionKernel),
        seeds: [0, 1, 2, 3],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InScalar("x", 0).InScalar("y", 0),
            1 => Scalars(0, 0).InScalar("x", 0).InScalar("y", 1),
            2 => Scalars(1, 0).InScalar("x", 2).InScalar("y", 2),
            _ => Scalars(0, 0).InScalar("x", 1).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchNestedDivisionKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 or 1 => Throws<DivideByZeroException>(),
            _ => null,
        });

    // C#: a[i] += x / y reads the element first: a null array throws NullReferenceException even when y is 0, and an
    // array with y = 0 throws DivideByZeroException; 3 + 8 / 2 = 7
    internal static readonly DifferentialCase s_elementThenDivision = Create(
        nameof(K.ElementThenDivisionKernel),
        seeds: [0, 1, 2, 3],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("x", 8).InScalar("y", 0),
            1 => Scalars(7, 0).InNullable("a", new[] { 3 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 2),
            2 => Scalars(0, 0).InNullable("a", new[] { 3 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 0),
            _ => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("x", 8).InScalar("y", 1),
        },
        launch: static (b, s) => K.LaunchElementThenDivisionKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("x"),
            b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 or 3 => Throws<NullReferenceException>(),
            2 => Throws<DivideByZeroException>(),
            _ => null,
        });

    // C#: a[i].X = x / y checks the element first: a null array throws NullReferenceException even when y is 0, and an
    // array with y = 0 throws DivideByZeroException; 8 / 2 = 4
    internal static readonly DifferentialCase s_fieldOfElementThenDivision = Create(
        nameof(K.FieldOfElementThenDivisionKernel),
        seeds: [0, 1, 2, 3],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<EvalOrderHolder>("a", null, readOnly: true).InScalar("i", 0).InScalar("x", 8).InScalar("y", 0),
            1 => Scalars(4, 0).InNullable("a", Holders(3), OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 2),
            2 => Scalars(0, 0).InNullable("a", Holders(3), OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 0),
            _ => Scalars(0, 0).InNullable<EvalOrderHolder>("a", null, readOnly: true).InScalar("i", 0).InScalar("x", 8).InScalar("y", 1),
        },
        launch: static (b, s) => K.LaunchFieldOfElementThenDivisionKernel(
            b.Get<int>("o"), b.GetNullable<EvalOrderHolder>("a"), b.GetScalar<int>("i"),
            b.GetScalar<int>("x"), b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 or 3 => Throws<NullReferenceException>(),
            2 => Throws<DivideByZeroException>(),
            _ => null,
        });

    // C#: a[0] is read before the division, and the null check comes first: a null array throws NullReferenceException
    // even when y is 0; with an array and y = 0 the division throws DivideByZeroException; 10 / (8 / 2) = 2
    internal static readonly DifferentialCase s_nullThenDivide = Create(
        nameof(K.NullThenDivideKernel),
        seeds: [0, 1, 2],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("x", 8).InScalar("y", 0),
            1 => Scalars(2, 0).InNullable("a", new[] { 10 }, OutputPolicy.Exact).InScalar("x", 8).InScalar("y", 2),
            _ => Scalars(0, 0).InNullable("a", new[] { 10 }, OutputPolicy.Exact).InScalar("x", 8).InScalar("y", 0),
        },
        launch: static (b, s) => K.LaunchNullThenDivideKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("x"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 => Throws<NullReferenceException>(),
            2 => Throws<DivideByZeroException>(),
            _ => null,
        });

    // C#: the division runs first: a null array with y = 0 throws DivideByZeroException, with y = 2 NullReferenceException;
    // 8 / 2 + 10 = 14
    internal static readonly DifferentialCase s_divideThenNull = Create(
        nameof(K.DivideThenNullKernel),
        seeds: [0, 1, 2],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("x", 8).InScalar("y", 0),
            1 => Scalars(14, 0).InNullable("a", new[] { 10 }, OutputPolicy.Exact).InScalar("x", 8).InScalar("y", 2),
            _ => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("x", 8).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchDivideThenNullKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("x"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 => Throws<DivideByZeroException>(),
            2 => Throws<NullReferenceException>(),
            _ => null,
        });

    // C#: c[0] is checked before the index runs: a null c throws NullReferenceException even when y is 0; with c
    // non-null the index x / y runs before the null check of the chosen array: a = { 10 } with y = 0 throws
    // DivideByZeroException, a = null with 8 / 8 throws NullReferenceException; 8 / 2 = 4 reads a[4] = 50
    internal static readonly DifferentialCase s_checkedArrayThenDivision = Create(
        nameof(K.CheckedArrayThenDivisionKernel),
        seeds: [0, 1, 2, 3],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("c", null, readOnly: true).InNullable("a", new[] { 10 }, OutputPolicy.Exact).InScalar("x", 8).InScalar("y", 0),
            1 => Scalars(50, 0).InNullable("c", new[] { 1 }, OutputPolicy.Exact).InNullable("a", new[] { 10, 20, 30, 40, 50 }, OutputPolicy.Exact).InScalar("x", 8).InScalar("y", 2),
            2 => Scalars(0, 0).InNullable("c", new[] { 1 }, OutputPolicy.Exact).InNullable("a", new[] { 10 }, OutputPolicy.Exact).InScalar("x", 8).InScalar("y", 0),
            _ => Scalars(0, 0).InNullable("c", new[] { 1 }, OutputPolicy.Exact).InNullable<int>("a", null, readOnly: true).InScalar("x", 8).InScalar("y", 8),
        },
        launch: static (b, s) => K.LaunchCheckedArrayThenDivisionKernel(
            b.Get<int>("o"), b.GetNullable<int>("c"), b.GetNullable<int>("a"), b.GetScalar<int>("x"),
            b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 or 3 => Throws<NullReferenceException>(),
            2 => Throws<DivideByZeroException>(),
            _ => null,
        });

    // C#: a[i] = x / y runs the division before the store: a null array with y = 0 throws DivideByZeroException, with
    // y = 2 NullReferenceException; with an array, 8 / 2 = 4 is stored and 0 is returned
    internal static readonly DifferentialCase s_nullElementDivide = Create(
        nameof(K.NullElementDivideKernel),
        seeds: [0, 1, 2],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("x", 8).InScalar("y", 0),
            1 => Scalars(0, 0).InNullable("a", new[] { 1 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 2),
            _ => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("x", 8).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchNullElementDivideKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("x"),
            b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 => Throws<DivideByZeroException>(),
            2 => Throws<NullReferenceException>(),
            _ => null,
        });

    internal static readonly DifferentialCase s_parenthesizedNullElementDivide = Create(
        nameof(K.ParenthesizedNullElementDivideKernel),
        seeds: [0, 1, 2],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("x", 8).InScalar("y", 0),
            1 => Scalars(0, 0).InNullable("a", new[] { 1 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("x", 8).InScalar("y", 2),
            _ => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("x", 8).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchParenthesizedNullElementDivideKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("x"),
            b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed switch
        {
            0 => Throws<DivideByZeroException>(),
            2 => Throws<NullReferenceException>(),
            _ => null,
        });

    // a is null and the conversion of w divides by zero: C# evaluates a[i] first, so the null error wins
    internal static readonly DifferentialCase s_elementPlusThrowingConversion = Create(
        nameof(K.ElementPlusThrowingConversionKernel),
        seeds: [0, 1],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("y", 0),
            _ => Scalars(51, 0).InNullable("a", new[] { 1 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchElementPlusThrowingConversionKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 0 ? Throws<NullReferenceException>() : null);

    // The mirrored form: the conversion of w runs first, so the division error wins
    internal static readonly DifferentialCase s_throwingConversionPlusElement = Create(
        nameof(K.ThrowingConversionPlusElementKernel),
        seeds: [0, 1],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("y", 0),
            _ => Scalars(51, 0).InNullable("a", new[] { 1 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchThrowingConversionPlusElementKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 0 ? Throws<DivideByZeroException>() : null);

    // a is null and y is 0: C# evaluates the argument a[i] first, so the null error wins
    internal static readonly DifferentialCase s_callWithElementThenDivision = Create(
        nameof(K.CallWithElementThenDivisionKernel),
        seeds: [0, 1],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("y", 0),
            _ => Scalars(51, 0).InNullable("a", new[] { 1 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchCallWithElementThenDivisionKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 0 ? Throws<NullReferenceException>() : null);

    // The mirrored arguments: the division runs first, so the division error wins
    internal static readonly DifferentialCase s_callWithDivisionThenElement = Create(
        nameof(K.CallWithDivisionThenElementKernel),
        seeds: [0, 1],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("y", 0),
            _ => Scalars(51, 0).InNullable("a", new[] { 1 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchCallWithDivisionThenElementKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 0 ? Throws<DivideByZeroException>() : null);

    // a is null and the conversion of the argument w divides by zero: a[i] is evaluated first, so the null error wins
    internal static readonly DifferentialCase s_callWithElementThenThrowingConversion = Create(
        nameof(K.CallWithElementThenThrowingConversionKernel),
        seeds: [0, 1],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("y", 0),
            _ => Scalars(51, 0).InNullable("a", new[] { 1 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchCallWithElementThenThrowingConversionKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 0 ? Throws<NullReferenceException>() : null);

    // a is null and the inner operator macro divides by zero: the outer left operand a[i] is evaluated first, so the
    // null error wins. C#: (3 * 10 + 50) is the right operand, then 1 * 10 + 80 = 90
    internal static readonly DifferentialCase s_macroWithElementThenNestedDivision = Create(
        nameof(K.MacroWithElementThenNestedDivisionKernel),
        seeds: [0, 1],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("i", 0).InScalar("y", 0),
            _ => Scalars(90, 0).InNullable("a", new[] { 1 }, OutputPolicy.Exact).InScalar("i", 0).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchMacroWithElementThenNestedDivisionKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("i"), b.GetScalar<int>("y"),
            gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 0 ? Throws<NullReferenceException>() : null,
        // The operator macro has no C# body to run: AddIn(ref result, in left, right) is left * 10 + right, called
        // with the outer left operand first, then the inner call
        reference: static (b, _) =>
        {
            var a = b.GetNullable<int>("a");
            int i = b.GetScalar<int>("i");
            int y = b.GetScalar<int>("y");
            int left = a is null ? throw new NullReferenceException() : a[i];
            int right = 3 * 10 + 100 / y;
            b.Get<int>("o")[0] = left * 10 + right;
        });

    // a is null and the inner operator macro divides by zero: the condition reads a[0] first, so the null error wins.
    // C#: the left operand is default (0), so 0 * 10 + (3 * 10 + 50) = 80
    internal static readonly DifferentialCase s_macroDefaultConditionalThenNestedDivision = Create(
        nameof(K.MacroDefaultConditionalThenNestedDivisionKernel),
        seeds: [0, 1],
        inputs: static seed => seed switch
        {
            0 => Scalars(0, 0).InNullable<int>("a", null, readOnly: true).InScalar("y", 0),
            _ => Scalars(80, 0).InNullable("a", new[] { 1 }, OutputPolicy.Exact).InScalar("y", 2),
        },
        launch: static (b, s) => K.LaunchMacroDefaultConditionalThenNestedDivisionKernel(
            b.Get<int>("o"), b.GetNullable<int>("a"), b.GetScalar<int>("y"), gridDimX: s.GridX, blockDimX: s.BlockX),
        thrown: static seed => seed == 0 ? Throws<NullReferenceException>() : null,
        reference: static (b, _) =>
        {
            var a = b.GetNullable<int>("a");
            int y = b.GetScalar<int>("y");
            int left = a is null ? throw new NullReferenceException() : a[0] > 0 ? 0 : 0;
            int right = 3 * 10 + 100 / y;
            b.Get<int>("o")[0] = left * 10 + right;
        });

    // C#: a[0] is read (1) with k = 0, k becomes 1, b[0] = 5 writes the same element: 1 + 5 = 6 (10 if the value ran first)
    internal static readonly DifferentialCase s_aliasedSequence = Create(
        nameof(K.AliasedSequenceKernel),
        seeds: [0],
        inputs: static _ => Scalars(6, 0).In("a", new[] { 1, 2 }).InScalar("k", 0),
        launch: static (b, s) => K.LaunchAliasedSequenceKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("k"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: u = 3, t = 4: 3 * 10 + 4 = 34 (44 if t++ yielded the new value); -1: u = -1, t = 0: -10
    internal static readonly DifferentialCase s_postIncrementAssign = Create(
        nameof(K.PostIncrementAssignKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(34, 0).InScalar("t", 3)
            : Scalars(-10, 0).InScalar("t", -1),
        launch: static (b, s) => K.LaunchPostIncrementAssignKernel(
            b.Get<int>("o"), b.GetScalar<int>("t"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: a[j++] names a[0] with j = 0, then (int)j is 1: a[0] = 1; j = 1: a[1] = 2 and a[0] stays 0
    internal static readonly DifferentialCase s_wideIndexWrite = Create(
        nameof(K.WideIndexWriteKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(1, 0).In("a", new[] { 0, 0 }).InScalar<ulong>("j", 0)
            : Scalars(0, 0).In("a", new[] { 0, 0 }).InScalar<ulong>("j", 1),
        launch: static (b, s) => K.LaunchWideIndexWriteKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<ulong>("j"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the index 2^32 of an array of two elements is out of range
    internal static readonly DifferentialCase s_wideIndexWriteOutOfRange = Create(
        nameof(K.WideIndexWriteKernel),
        seeds: [0],
        inputs: static _ => Scalars(0, 0).In("a", new[] { 0, 0 }).InScalar<ulong>("j", 4294967296),
        launch: static (b, s) => K.LaunchWideIndexWriteKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<ulong>("j"), gridDimX: s.GridX, blockDimX: s.BlockX),
        // The release CUDA build does not check an index, so it runs the seed only when the build is checked
        thrown: static _ => Throws<IndexOutOfRangeException>(DiffPaths.CheckedPaths(checkedBuildOnlyOnCuda: true)),
        nameSuffix: "OutOfRange");

    // C#: a[0] += 3 with j = 0, j becomes 1: 3 * 10 + 1 = 31; j = 1: a[1] += 3, j = 2: 0 * 10 + 2 = 2
    internal static readonly DifferentialCase s_wideIndexCompound = Create(
        nameof(K.WideIndexCompoundKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(31, 0).In("a", new[] { 0, 0 }).InScalar<ulong>("j", 0)
            : Scalars(2, 0).In("a", new[] { 0, 0 }).InScalar<ulong>("j", 1),
        launch: static (b, s) => K.LaunchWideIndexCompoundKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<ulong>("j"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the element 2^32 of an array of two elements is read before the add
    internal static readonly DifferentialCase s_wideIndexCompoundOutOfRange = Create(
        nameof(K.WideIndexCompoundKernel),
        seeds: [0],
        inputs: static _ => Scalars(0, 0).In("a", new[] { 0, 0 }).InScalar<ulong>("j", 4294967296),
        launch: static (b, s) => K.LaunchWideIndexCompoundKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<ulong>("j"), gridDimX: s.GridX, blockDimX: s.BlockX),
        // The release CUDA build does not check an index, so it runs the seed only when the build is checked
        thrown: static _ => Throws<IndexOutOfRangeException>(DiffPaths.CheckedPaths(checkedBuildOnlyOnCuda: true)),
        nameSuffix: "OutOfRange");

    // C#: d[0] = 1.0 + 1 (k is 1 when the value is read) = 2.0, k = 1: 2.0 * 10 + 1 = 21; k = 1: d[1] = 10.0 + 2 = 12.0,
    // k = 2: 1.0 * 10 + 2 = 12
    internal static readonly DifferentialCase s_targetWritesValueReads = Create(
        nameof(K.TargetWritesValueReadsKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(21, 0).In("d", new[] { 1.0, 10.0 }).InScalar("k", 0)
            : Scalars(12, 0).In("d", new[] { 1.0, 10.0 }).InScalar("k", 1),
        launch: static (b, s) => K.LaunchTargetWritesValueReadsKernel(
            b.Get<int>("o"), b.Get<double>("d"), b.GetScalar<int>("k"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: a[1] is chosen and read (9) with k = 1, the value is 1 and k becomes 2: a[1] = 10;
    // 7 * 1000 + 10 * 100 + 4 * 10 + 2 = 8042 (7952 if the value ran first and the target were a[2])
    internal static readonly DifferentialCase s_valueWritesIndex = Create(
        nameof(K.ValueWritesIndexKernel),
        seeds: [0],
        inputs: static _ => Scalars(8042, 0).In("a", new[] { 7, 9, 4 }).InScalar("k", 1),
        launch: static (b, s) => K.LaunchValueWritesIndexKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("k"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: a[0] is read (1), Bump writes 5 to it and returns 1: 1 + 1 = 2 (6 if the call ran first)
    internal static readonly DifferentialCase s_callWritesTarget = Create(
        nameof(K.CallWritesTargetKernel),
        seeds: [0],
        inputs: static _ => Scalars(2, 0).In("a", new[] { 1 }),
        launch: static (b, s) => K.LaunchCallWritesTargetKernel(
            b.Get<int>("o"), b.Get<int>("a"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the target is a[0] (k = 0 when it is chosen), the count is 1: -8 >>> 1 = 2147483644 (-8 if a[1] was the target)
    internal static readonly DifferentialCase s_elementShiftCountWritesIndex = Create(
        nameof(K.ElementShiftCountWritesIndexKernel),
        seeds: [0],
        inputs: static _ => Scalars(2147483644, 0).In("a", new[] { -8, -8 }).InScalar("k", 0),
        launch: static (b, s) => K.LaunchElementShiftCountWritesIndexKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.GetScalar<int>("k"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the index expression b[k++] runs once: k is 1 at the end
    internal static readonly DifferentialCase s_indexOfIndexOnce = Create(
        nameof(K.IndexOfIndexOnceKernel),
        seeds: [0],
        inputs: static _ => Scalars(1, 0)
            .In("a", new[] { 0, 0 })
            .In("b", new[] { 0, 1 })
            .InScalar("k", 0)
            .InScalar("x", 5),
        launch: static (b, s) => K.LaunchIndexOfIndexOnceKernel(
            b.Get<int>("o"), b.Get<int>("a"), b.Get<int>("b"), b.GetScalar<int>("k"), b.GetScalar<int>("x"),
            gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: q and r name the same variable, r++ makes it 4 and q returns 4
    internal static readonly DifferentialCase s_inThenRef = Create(
        nameof(K.InThenRefKernel),
        seeds: [0],
        inputs: static _ => Scalars(4, 4).InScalar("x", 3),
        launch: static (b, s) => K.LaunchInThenRefKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: s++ yields 32767 and wraps s to -32768: 32767 - (-32768) = 65535
    internal static readonly DifferentialCase s_narrowIncrement = Create(
        nameof(K.NarrowIncrementKernel),
        seeds: [0],
        inputs: static _ => Scalars(65535, 0),
        launch: static (b, s) => K.LaunchNarrowIncrementKernel(
            b.Get<int>("o"), gridDimX: s.GridX, blockDimX: s.BlockX));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SignedShiftAssign_UnsignedShiftOfNegative_IsLogical() =>
        DifferentialRunner.Run(s_signedUnsignedShiftAssign);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ElementShiftAssign_UnsignedShiftWithWideCount_MasksTheCount() =>
        DifferentialRunner.Run(s_elementUnsignedShiftAssign);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignment_ValueWritesTheTarget_ReadsTheTargetFirst() =>
        DifferentialRunner.Run(s_compoundValueWritesTarget);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignment_ArraysAlias_ReadsTheElementBeforeTheValueWritesIt() =>
        DifferentialRunner.Run(s_aliasedArrays);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignment_ValueIncrementsTheTarget_ReadsTheTargetFirst() =>
        DifferentialRunner.Run(s_selfIncrementInValue);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SimpleAssignment_ValueChangesTheIndex_StoresToTheElementNamed() =>
        DifferentialRunner.Run(s_elementThenIndexWrite);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SimpleAssignment_ValueChangesTheIndexOfAFieldTarget_StoresToTheFieldNamed() =>
        DifferentialRunner.Run(s_fieldOfElementThenIndexWrite);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ShiftAssignment_CountWritesTheTarget_ReadsTheTargetFirst() =>
        DifferentialRunner.Run(s_shiftCountWritesTarget);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void LogicalAndAssignment_ValueWritesTheTarget_ReadsTheTargetFirst() =>
        DifferentialRunner.Run(s_logicalAndAssignWritesTarget);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void RefParameters_NameTheSameVariable_SeeEachOthersWrites() =>
        DifferentialRunner.Run(s_refAlias);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void RefParameter_NamesAnElementTheValueWrites_ReadsTheElementFirst() =>
        DifferentialRunner.Run(s_refCompound);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void NestedDivision_ADivisorIsZero_ThrowsDivideByZero() =>
        DifferentialRunner.Run(s_nestedDivision);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CompoundAssignment_NullArrayAndZeroDivisor_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_elementThenDivision);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void FieldAssignment_NullArrayAndZeroDivisor_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_fieldOfElementThenDivision);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Division_NullArrayInTheDividend_ThrowsNullReferenceBeforeTheDivision() =>
        DifferentialRunner.Run(s_nullThenDivide);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Division_DivisionBeforeANullArray_ThrowsDivideByZeroFirst() =>
        DifferentialRunner.Run(s_divideThenNull);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ElementRead_NullInTheArrayExpressionAndZeroDivisor_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_checkedArrayThenDivision);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ElementAssignment_NullArrayAndZeroDivisor_ThrowsDivideByZeroFirst() =>
        DifferentialRunner.Run(s_nullElementDivide);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ElementAssignment_ParenthesizedNullArrayAndZeroDivisor_ThrowsDivideByZeroFirst() =>
        DifferentialRunner.Run(s_parenthesizedNullElementDivide);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Addition_NullElementAndThrowingConversion_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_elementPlusThrowingConversion);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Addition_ThrowingConversionAndNullElement_ThrowsDivideByZeroFirst() =>
        DifferentialRunner.Run(s_throwingConversionPlusElement);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CallArguments_NullElementAndZeroDivisor_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_callWithElementThenDivision);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CallArguments_ZeroDivisorAndNullElement_ThrowsDivideByZeroFirst() =>
        DifferentialRunner.Run(s_callWithDivisionThenElement);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CallArguments_NullElementAndThrowingConversion_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_callWithElementThenThrowingConversion);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroOperands_NullElementAndNestedZeroDivisor_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_macroWithElementThenNestedDivision);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void MacroOperands_TypelessConditionalAndNestedZeroDivisor_ThrowsNullReferenceFirst() =>
        DifferentialRunner.Run(s_macroDefaultConditionalThenNestedDivision);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignment_IndexMovesOnInTheTarget_ReadsTheElementTheValueWrites() =>
        DifferentialRunner.Run(s_aliasedSequence);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SimpleAssignment_PostIncrementValue_YieldsTheOldValue() =>
        DifferentialRunner.Run(s_postIncrementAssign);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SimpleAssignment_UnsignedIndexMovesOn_StoresToTheElementNamed() =>
        DifferentialRunner.Run(s_wideIndexWrite);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void SimpleAssignment_UnsignedIndexBeyondTheArray_ThrowsIndexOutOfRange() =>
        DifferentialRunner.Run(s_wideIndexWriteOutOfRange);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignment_UnsignedIndexMovesOn_AddsToTheElementNamed() =>
        DifferentialRunner.Run(s_wideIndexCompound);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CompoundAssignment_UnsignedIndexBeyondTheArray_ThrowsIndexOutOfRange() =>
        DifferentialRunner.Run(s_wideIndexCompoundOutOfRange);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignment_IndexMovesOnInTheTargetAndTheValueReadsIt_SeesTheNewIndex() =>
        DifferentialRunner.Run(s_targetWritesValueReads);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignment_ValueMovesTheIndexOn_KeepsTheTargetChosenFirst() =>
        DifferentialRunner.Run(s_valueWritesIndex);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignment_CallWritesTheTarget_ReadsTheTargetFirst() =>
        DifferentialRunner.Run(s_callWritesTarget);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ShiftAssignment_CountWritesTheIndex_KeepsTheTargetChosenFirst() =>
        DifferentialRunner.Run(s_elementShiftCountWritesIndex);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignment_IndexOfAnIndex_MovesOnOnce() =>
        DifferentialRunner.Run(s_indexOfIndexOnce);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InAndRefParameters_NameTheSameVariable_SeeTheIncrement() =>
        DifferentialRunner.Run(s_inThenRef);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ShortIncrement_AtTheMaximum_YieldsTheOldValueAndWraps() =>
        DifferentialRunner.Run(s_narrowIncrement);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IncrementChain_OneHundredThirtyTerms_SumsTheOperandsInOrder() =>
        DifferentialRunner.Run(s_longIncrementChain);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IncrementSum_SequencedAdditionOnTheRight_SumsTheOperandsInOrder() =>
        DifferentialRunner.Run(s_incrementOnTheRight);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void DecrementChain_LeftChain_SubtractsTheOperandsInOrder() =>
        DifferentialRunner.Run(s_decrementChain);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void DecrementChain_SequencedSubtractionOnTheRight_SubtractsTheOperandsInOrder() =>
        DifferentialRunner.Run(s_decrementOnTheRight);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AlternatingChain_OneHundredThirtyTerms_AppliesTheSignsInOrder() =>
        DifferentialRunner.Run(s_longAlternatingChain);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RemainderChain_OperandsChangeTheVariable_UsesTheValuesInOrder() =>
        DifferentialRunner.Run(s_remainderChain);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void DivisionChain_OperandsChangeTheVariable_UsesTheValuesInOrder() =>
        DifferentialRunner.Run(s_divisionChain);

    // C#: x++ added 130 times is n + (n+1) + ... + (n+129) = 130n + 8385
    internal static readonly DifferentialCase s_longIncrementChain = Create(
        nameof(K.LongIncrementChainKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(8385, 0).InScalar("x", 0)
            : Scalars(9295, 0).InScalar("x", 7),
        launch: static (b, s) => K.LaunchLongIncrementChainKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: n + ((n+1) + (n+2)) = 3n + 3
    internal static readonly DifferentialCase s_incrementOnTheRight = Create(
        nameof(K.IncrementOnTheRightKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(3, 0).InScalar("x", 0)
            : Scalars(24, 0).InScalar("x", 7),
        launch: static (b, s) => K.LaunchIncrementOnTheRightKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#, d = 7: (d += 100) is 107, (d -= 90) is 17 and 107 % 17 is 5; (d -= 14) is 3 and 5 % 3 is 2
    internal static readonly DifferentialCase s_remainderChain = Create(
        nameof(K.RemainderChainKernel),
        seeds: [0],
        inputs: static _ => Scalars(2, 0).InScalar("d", 7.0),
        launch: static (b, s) => K.LaunchRemainderChainKernel(
            b.Get<int>("o"), b.GetScalar<double>("d"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#, x = 5: (x += 1000) is 1005, (x -= 990) is 15 and 1005 / 15 is 67; (x -= 2) is 13 and 67 / 13 is 5
    internal static readonly DifferentialCase s_divisionChain = Create(
        nameof(K.DivisionChainKernel),
        seeds: [0],
        inputs: static _ => Scalars(5, 0).InScalar("x", 5),
        launch: static (b, s) => K.LaunchDivisionChainKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: n - (n+1) - (n+2) = -n - 3
    internal static readonly DifferentialCase s_decrementChain = Create(
        nameof(K.DecrementChainKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(-3, 0).InScalar("x", 0)
            : Scalars(-10, 0).InScalar("x", 7),
        launch: static (b, s) => K.LaunchDecrementChainKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: n - ((n+1) - (n+2)) = n + 1
    internal static readonly DifferentialCase s_decrementOnTheRight = Create(
        nameof(K.DecrementOnTheRightKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(1, 0).InScalar("x", 0)
            : Scalars(8, 0).InScalar("x", 7),
        launch: static (b, s) => K.LaunchDecrementOnTheRightKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // C#: the terms are n, n+1, ..., n+129 and the signs alternate + - + -, so each pair (n+2j) - (n+2j+1) is -1 and
    // the 65 pairs give -65 for every n
    internal static readonly DifferentialCase s_longAlternatingChain = Create(
        nameof(K.LongAlternatingChainKernel),
        seeds: [0, 1],
        inputs: static seed => seed == 0
            ? Scalars(-65, 0).InScalar("x", 0)
            : Scalars(-65, 0).InScalar("x", 7),
        launch: static (b, s) => K.LaunchLongAlternatingChainKernel(
            b.Get<int>("o"), b.GetScalar<int>("x"), gridDimX: s.GridX, blockDimX: s.BlockX));

    // A buffer o of the result and of what a ref parameter names, and the numbers C# gives for them
    private static DiffBuffers Scalars(int result, int second) => new DiffBuffers()
        .Out<int>("o", Cells, OutputPolicy.Exact)
        .In("expected", new[] { result, second }, OutputPolicy.Exact, readOnly: true);

    private static EvalOrderHolder[] Holders(params int[] values)
    {
        var holders = new EvalOrderHolder[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            holders[i].X = values[i];
        }

        return holders;
    }

    private static ExceptionPolicy Throws<TException>(DiffPath? paths = null)
        where TException : Exception =>
        new(typeof(TException), paths ?? DiffPaths.CheckedPaths());

    // One thread, the oracle is the C# of the kernel; a seed with a policy throws, the others return the number in
    // "expected"
    private static DifferentialCase Create(
        string kernel,
        int[] seeds,
        Func<int, DiffBuffers> inputs,
        Action<DiffBuffers, LaunchShape> launch,
        Func<int, ExceptionPolicy?>? thrown = null,
        IReadOnlyDictionary<DiffPath, string>? skipped = null,
        string? nameSuffix = null,
        Action<DiffBuffers, LaunchShape>? reference = null) =>
        new(DiffKernelNames.Of(typeof(K), kernel, nameSuffix))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = seeds,
            Inputs = (rng, _) => inputs(rng.Seed),
            Launch = launch,
            OracleIsLaunch = reference is null,
            Reference = reference,
            SkippedPaths = skipped,
            ExpectedException = thrown is null ? null : (rng, _) => thrown(rng.Seed),
            Verify = static (b, _) => b.Get<int>("o").AsSpan().SequenceEqual(b.Get<int>("expected"))
                ? PropertyResult.Passed
                : PropertyResult.Failed(
                    $"o is [{string.Join(", ", b.Get<int>("o"))}], C# gives [{string.Join(", ", b.Get<int>("expected"))}]"),
        };
}
