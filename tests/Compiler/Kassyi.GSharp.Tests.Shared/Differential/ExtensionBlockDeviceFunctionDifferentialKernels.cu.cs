#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Static <c>[GpuDeviceFunction]</c> members of C# 14 extension blocks. C# compiles each of them to a static method of
/// the class around the block, so the overloads of the blocks and of the class share one set of device names. The
/// class is internal: a generator test compiles this file next to the test assembly, and a public block member of the
/// assembly would make every call of it ambiguous.
/// </summary>
internal struct ExtensionBlockBox<T> where T : unmanaged
{
    public T Value;
}

internal static partial class ExtensionBlockDeviceFunctions
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int Twice(int x) => x * 2;

        [GpuDeviceFunction]
        public static int Twice(long x) => (int)x * 3;

        // Another overload than the class's own Rescale(int): int.Rescale(x) calls this one, as C# binds it
        [GpuDeviceFunction]
        public static int Rescale(long x) => (int)x * 7;

        // The host class has BlockOptional(): int.BlockOptional() is this one, with its default 11
        [GpuDeviceFunction]
        public static int BlockOptional(int x = 11) => x + 100;

        // The host class has BlockInArgument(int)
        [GpuDeviceFunction]
        public static int BlockInArgument(in int x) => x + 200;

        // The host class has BlockNullable(int?): the call with null is this one
        [GpuDeviceFunction]
        public static int BlockNullable(long? x) => x.HasValue ? 7 : 3;

        // An escaped identifier and a method type parameter that nothing uses
        [GpuDeviceFunction]
        public static int @class<T>(int x) => x + 400;

        // Reaches a barrier: called through the resume protocol, and run by a managed state machine
        [GpuDeviceFunction]
        public static int SyncAdd(int x)
        {
            Gpu.SyncThreads();
            return x + 1;
        }
    }

    // Does not name its type parameter: the same function for every type argument
    extension<T>(ExtensionBlockBox<T> box) where T : unmanaged
    {
        [GpuDeviceFunction]
        public static int Four() => 4;
    }

    extension(long other)
    {
        [GpuDeviceFunction]
        public static int Twice(short x) => x * 4;
    }

    [GpuDeviceFunction]
    public static int Twice(byte x) => x * 5;

    [GpuDeviceFunction]
    public static int Rescale(int x) => x * 10;

    [GpuDeviceFunction]
    public static int BlockOptional() => 1;

    [GpuDeviceFunction]
    public static int BlockInArgument(int x) => x + 300;

    [GpuDeviceFunction]
    public static int BlockNullable(int? x) => x.HasValue ? 5 : 1;

    [GpuDeviceFunction]
    public static int Chain(int x) => int.Twice(x) + 1;
}

/// <summary>
/// The kernels that call <see cref="ExtensionBlockDeviceFunctions"/>. ExtensionBlockDeviceFunctionDifferentialTests runs
/// them on every path, and ExtensionBlockDeviceFunctionGeneratorTests builds the same shapes.
/// </summary>
[SkipSnapshotConsistency("Verified by ExtensionBlockDeviceFunctionDifferentialTests and ExtensionBlockDeviceFunctionGeneratorTests")]
public static partial class ExtensionBlockDeviceFunctionDifferentialKernels
{
    public static readonly string[] Columns = ["int_overload", "long_overload", "other_block", "class_overload", "chain", "block_not_class", "generic_block", "optional", "in_argument", "null_argument", "escaped_identifier"];

    [GpuKernel]
    public static void ExtensionBlockStaticKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= xs.Length) return;
        int x = xs[tid] & 0x3FF;
        int o = tid * 11;
        r[o + 0] = int.Twice(x);
        r[o + 1] = int.Twice((long)x);
        r[o + 2] = long.Twice((short)(x & 0x7F));
        r[o + 3] = ExtensionBlockDeviceFunctions.Twice((byte)(x & 0x7F));
        r[o + 4] = ExtensionBlockDeviceFunctions.Chain(x);
        // Binds the block's Rescale(long), not the class's Rescale(int)
        r[o + 5] = int.Rescale(x);
        r[o + 6] = ExtensionBlockBox<int>.Four();
        // Each call binds the block's member, not the class's overload of the same name
        r[o + 7] = int.BlockOptional();
        r[o + 8] = int.BlockInArgument(x);
        r[o + 9] = int.BlockNullable(null);
        r[o + 10] = int.@class<byte>(x);
    }

    [GpuKernel]
    public static void ExtensionBlockSuspendingKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = xs[tid] & 0x3FF;
        r[tid] = int.SyncAdd(x);
    }
}
