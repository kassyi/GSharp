#nullable enable
using System.Runtime.CompilerServices;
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

internal struct ExtensionBlockPoint
{
    public int X;
    public int Y;
}

[InlineArray(4)]
internal struct ExtensionBlockFour
{
    private int _element;
}

internal unsafe struct ExtensionBlockFixed
{
    public fixed int B[4];
}

internal partial struct ExtensionBlockHolder
{
    public ExtensionBlockPoint Inner;

    public ExtensionBlockPoint Prop => Inner;

    // this and a field of this are variables inside a method of a struct
    [GpuDeviceFunction]
    public int ThroughThis() => int.ByRefHolder(this) + int.ByRefInt(Inner.X);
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

        // More than one parameter: every argument of the call is written again
        [GpuDeviceFunction]
        public static int WeightedSum(int a, long b) => a * 3 + (int)b;

        // The caller-info parameter is omitted between the argument and the default that follows it
        [GpuDeviceFunction]
        public static int SkipLine(int x, [CallerLineNumber] int line = 0, int y = 7) => x + y * 10 + (line > 0 ? 100000 : 0);

        // Out variables: the class has OutScaled(int, out int), which a call written with out var would also fit
        [GpuDeviceFunction]
        public static int OutScaled(int a, out long x)
        {
            x = (long)a * 3 + 1;
            return 9;
        }

        // The class has LineOnly(int): the call that omits the caller-info parameter is this one, with the line of its site
        [GpuDeviceFunction]
        public static int LineOnly(int x, [CallerLineNumber] int line = 0) => x + (line > 0 ? 100000 : 0);

        // Defaults that the C# writer of a constant must give exactly: NaN, an infinity, a negative zero, a character
        [GpuDeviceFunction]
        public static int Specials(double a = double.NaN, double b = double.PositiveInfinity, double c = -0.0,
            float f = float.NegativeInfinity, char ch = '\n') =>
            (a != a ? 1 : 0) + (b > double.MaxValue ? 2 : 0) + (1.0 / c < 0 ? 4 : 0) + (f < float.MinValue ? 8 : 0) +
            (ch == '\n' ? 16 : 0);

        // Takes a variable by reference: the written call passes it with in, and a value that is not a variable by value
        [GpuDeviceFunction]
        public static int ByReference(in int x) => (x & 0x3FF) + 500;

        // Next to by-value overloads of the class: a call that does not pass the argument by reference binds the class's
        [GpuDeviceFunction]
        public static int ByRefInt(in int x) => (x & 0x3FF) + 900;

        [GpuDeviceFunction]
        public static int ByRefHolder(in ExtensionBlockHolder h) => h.Inner.X * 3 + 1;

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
    public static int OutScaled(int a, out int x)
    {
        x = a;
        return 90000;
    }

    [GpuDeviceFunction]
    public static int LineOnly(int x) => x + 7000000;

    [GpuDeviceFunction]
    public static int BlockInArgument(int x) => x + 300;

    [GpuDeviceFunction]
    public static int BlockNullable(int? x) => x.HasValue ? 5 : 1;

    [GpuDeviceFunction]
    public static int Chain(int x) => int.Twice(x) + 1;

    [GpuDeviceFunction]
    public static int ByRefInt(int x) => (x & 0x3FF) + 5000;

    [GpuDeviceFunction]
    public static int ByRefHolder(ExtensionBlockHolder h) => h.Inner.X * 30 + 1;

    [GpuDeviceFunction]
    public static ExtensionBlockPoint MakePoint(int x) => new ExtensionBlockPoint { X = x, Y = x + 1 };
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

    public static readonly string[] BindingColumns = ["two_arguments", "skipped_caller_info", "default_constants", "in_array_element", "in_local_field", "in_call_result_field", "in_property_result_field", "in_variable_chain", "out_variable", "out_discard", "out_typed", "caller_info_next_to_overload"];

    [GpuKernel]
    public static void ExtensionBlockBindingKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= xs.Length) return;
        int x = xs[tid] & 0x3FF;
        int o = tid * 12;
        ExtensionBlockPoint p = ExtensionBlockDeviceFunctions.MakePoint(x);
        ExtensionBlockHolder h = default;
        h.Inner = p;
        r[o + 0] = int.WeightedSum(x, x);
        r[o + 1] = int.SkipLine(x);
        r[o + 2] = int.Specials();
        // An array element, a field of a local, and a field of a variable chain are variables
        r[o + 3] = int.ByReference(xs[tid]);
        r[o + 4] = int.ByReference(p.X);
        r[o + 7] = int.ByReference(h.Inner.X);
        // The field of a returned value is a copy: passed by value
        r[o + 5] = int.ByReference(ExtensionBlockDeviceFunctions.MakePoint(x).X);
        r[o + 6] = int.ByReference(h.Prop.X);
        // The class has an overload with out int: the declared variable has the type of the block's parameter
        r[o + 8] = int.OutScaled(x, out var scaled) + (int)scaled;
        r[o + 9] = int.OutScaled(x, out _);
        r[o + 10] = int.OutScaled(x, out long typed) + (int)typed;
        r[o + 11] = int.LineOnly(x);
    }

    public static readonly string[] UnsafeColumns = ["this_of_struct", "inline_array_element", "pointer_indirection", "pointer_element", "fixed_buffer_element"];

    // Each argument is a variable that C# passes by reference to the in parameter, next to a by-value overload of the class
    [GpuKernel]
    public static unsafe void ExtensionBlockUnsafeKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= xs.Length) return;
        int x = xs[tid] & 0x3FF;
        int o = tid * 5;
        ExtensionBlockHolder h = default;
        h.Inner.X = x;
        ExtensionBlockFour four = default;
        four[1] = x;
        int* p = &x;
        ExtensionBlockFixed fixedBuffer = default;
        fixedBuffer.B[1] = x;
        r[o + 0] = h.ThroughThis();
        r[o + 1] = int.ByRefInt(four[1]);
        r[o + 2] = int.ByRefInt(*p);
        r[o + 3] = int.ByRefInt(p[0]);
        r[o + 4] = int.ByRefInt(fixedBuffer.B[1]);
    }

    // The local lives in the context of the managed state machine across the barrier
    [GpuKernel]
    public static void ExtensionBlockSuspendingInKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int v = xs[tid] & 0x3FF;
        Gpu.SyncThreads();
        r[tid] = int.ByRefInt(v);
    }

    [GpuKernel]
    public static void ExtensionBlockSuspendingKernel(int[] xs, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        int x = xs[tid] & 0x3FF;
        r[tid] = int.SyncAdd(x);
    }
}
