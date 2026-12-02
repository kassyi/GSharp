using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

// Forms that call a device function that reads Warp.ActiveMask() without a call expression to pass the iteration mask
// through: a method group, an operator macro target, a collection initializer Add and a collection builder
public static partial class IterationMaskUnsupportedKernels
{
    [GpuDeviceFunction]
    public static uint MaskOf() => Warp.ActiveMask();

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MethodGroupKernel(uint[] result)
    {
        Func<uint> read = MaskOf;
        result[ThreadIndex.X] = read();
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void OperatorMacroKernel(uint[] result)
    {
        MaskValue left = new MaskValue { Bits = 1u };
        MaskValue sum = left + left;
        result[ThreadIndex.X] = sum.Bits;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void CollectionInitializerKernel(uint[] result)
    {
        var bag = new MaskBag { 1u };
        result[ThreadIndex.X] = bag.Bits;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void CollectionBuilderKernel(uint[] result)
    {
        MaskBuilt built = [1u, 2u];
        result[ThreadIndex.X] = built.Bits;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void StructPropertyKernel(uint[] result)
    {
        var value = new MaskProperty();
        result[ThreadIndex.X] = value.Bits;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void StructConstructorKernel(uint[] result)
    {
        var value = new MaskConstructed(1);
        result[ThreadIndex.X] = value.Bits;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void StructConversionKernel(uint[] result)
    {
        var value = new MaskConverted();
        result[ThreadIndex.X] = (uint)value;
    }

    [GpuDeviceFunction]
    public static uint ReadThroughConstraint<T>() where T : IMaskReader => T.Read();

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void StaticAbstractKernel(uint[] result)
    {
        result[ThreadIndex.X] = ReadThroughConstraint<MaskReaderImpl>();
    }
}

public struct MaskProperty
{
    public uint Bits => Warp.ActiveMask();
}

public struct MaskConstructed
{
    public uint Bits;

    public MaskConstructed(int unused)
    {
        Bits = Warp.ActiveMask();
    }
}

public struct MaskConverted
{
    public static explicit operator uint(MaskConverted value) => Warp.ActiveMask();
}

public interface IMaskReader
{
    static abstract uint Read();
}

public partial struct MaskReaderImpl : IMaskReader
{
    [GpuDeviceFunction]
    public static uint Read() => Warp.ActiveMask();
}

public struct MaskValue
{
    public uint Bits;

    [GpuOperatorMacro(typeof(MaskMacros), nameof(MaskMacros.Add))]
    public static MaskValue operator +(MaskValue left, MaskValue right) => throw new GpuOnlyException();
}

public struct MaskCtx
{
    public int Calls;
}

public static partial class MaskMacros
{
    [GpuDeviceFunction]
    public static void Add(ref MaskCtx ctx, ref MaskValue result, MaskValue left, MaskValue right)
    {
        result.Bits = left.Bits + right.Bits + Warp.ActiveMask();
    }
}

public struct MaskBag : IEnumerable
{
    public uint Bits;

    public IEnumerator GetEnumerator() => throw new NotSupportedException();
}

public static partial class MaskBagExtensions
{
    [GpuDeviceFunction]
    public static void Add(this ref MaskBag bag, uint value)
    {
        bag.Bits += value + Warp.ActiveMask();
    }
}

[CollectionBuilder(typeof(MaskBuiltBuilder), nameof(MaskBuiltBuilder.Create))]
public struct MaskBuilt
{
    public uint Bits;

    public IEnumerator<uint> GetEnumerator() => throw new NotSupportedException();
}

public static partial class MaskBuiltBuilder
{
    [GpuDeviceFunction]
    public static MaskBuilt Create(ReadOnlySpan<uint> values) => new() { Bits = values[0] + Warp.ActiveMask() };
}
