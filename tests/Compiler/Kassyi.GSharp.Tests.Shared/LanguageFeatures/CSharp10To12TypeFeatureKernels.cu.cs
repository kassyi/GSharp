#nullable enable
global using static Kassyi.GSharp.Tests.Shared.LanguageFeatures.GlobalUsingHelpers;
global using GlobalAliasPoint = Kassyi.GSharp.Tests.Shared.LanguageFeatures.GlobalUsingPoint;

using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

public readonly record struct ReadonlyRecordPoint(int X, int Y);

// Non-positional record struct: an init property, a settable property and an object initializer (C# 10)
public record struct InitRecordPoint
{
    public int X { get; init; }

    public int Y { get; set; }
}

// A positional parameter that is matched by a field the record declares itself (C# 10)
public record struct FieldRecordPoint(int X, int Y)
{
    public int X = X;

    public int Y = Y;
}

// ToString and PrintMembers belong to the host; the kernel never calls them
public record struct LabelledRecordPoint(int X, int Y)
{
    public override string ToString() => "LabelledRecordPoint";

    private bool PrintMembers(System.Text.StringBuilder builder) => false;
}

public struct WithPlainPoint
{
    public int X;

    public int Y;
}

public readonly struct WithReadonlyPoint
{
    public int X { get; init; }

    public int Y { get; init; }
}

public struct WithNestedPoint
{
    public WithPlainPoint Inner;

    public int Tag;
}

// Field initializers run for a declared constructor, but not for new S() or default (C# 10)
public struct InitializedFieldsStruct
{
    public int X = 7;

    public int Y = 3;

    public int Z;

    public InitializedFieldsStruct(int z)
    {
        Z = z;
    }
}

public struct AutoDefaultInner
{
    public int A;

    public int B;
}

// The constructor leaves B, In and L unassigned; C# 11 zero-initializes them (auto-default struct)
public struct AutoDefaultStruct
{
    public int A;

    public int B;

    public AutoDefaultInner In;

    public long L { get; set; }

    public AutoDefaultStruct(int a)
    {
        A = a;
    }
}

public struct RequiredMembersStruct
{
    public required int X { get; init; }

    public required int Y;

    public int Z;
}

public struct InlineElement
{
    public int A;

    public int B;
}

[InlineArray(3)]
public struct InlineElementBuffer
{
    private InlineElement _element;
}

public struct InlineBufferHolder
{
    public int Tag;

    public InlineElementBuffer Items;
}

public interface IStaticFactory<T>
    where T : IStaticFactory<T>
{
    static abstract T Make(int v);

    static abstract int Id();

    static virtual int Default() => 5;
}

public partial struct StaticFactoryValue : IStaticFactory<StaticFactoryValue>
{
    public int V;

    [GpuDeviceFunction]
    public static StaticFactoryValue Make(int v) => new StaticFactoryValue { V = v };

    [GpuDeviceFunction]
    public static int Id() => 42;
}

public struct NativeBox
{
    public nint Value;
}

public struct GlobalUsingPoint
{
    public int X;

    public int Y;
}

public static partial class GlobalUsingHelpers
{
    [GpuDeviceFunction]
    public static int DoubleOf(int v) => v * 2;
}

public static partial class CSharp10To12TypeFeatureKernels
{
    [GpuDeviceFunction]
    public static int ReadonlyRecord(int t)
    {
        var p = new ReadonlyRecordPoint(t - 16, -t);
        var q = p with { X = 5 };
        return p.X * 100 + q.X + q.Y;
    }

    [GpuKernel]
    public static void ReadonlyRecordStructKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = ReadonlyRecord(t);
        var p = new ReadonlyRecordPoint(t - 16, -t);
        var q = p with { X = 5 };
        o[t + 32] = p.X * 100 + q.X + q.Y;
    }

    [GpuDeviceFunction]
    public static int InitRecord(int t)
    {
        var p = new InitRecordPoint { X = t - 16, Y = -t };
        var q = p with { X = 7 };
        return p.X * 100 + q.X + q.Y;
    }

    [GpuKernel]
    public static void RecordStructInitKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = InitRecord(t);
        var p = new InitRecordPoint { X = t - 16, Y = -t };
        var q = p with { X = 7 };
        o[t + 32] = p.X * 100 + q.X + q.Y;
    }

    [GpuDeviceFunction]
    public static int FieldRecord(int t)
    {
        var p = new FieldRecordPoint(t - 16, -t);
        p.X += 3;
        return p.X * 100 + p.Y;
    }

    [GpuKernel]
    public static void RecordStructPositionalFieldKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = FieldRecord(t);
        var p = new FieldRecordPoint(t - 16, -t);
        p.X += 3;
        o[t + 32] = p.X * 100 + p.Y;
    }

    [GpuDeviceFunction]
    public static int LabelledRecord(int t)
    {
        var p = new LabelledRecordPoint(t - 16, -t);
        return p.X * 100 + p.Y;
    }

    [GpuKernel]
    public static void RecordStructToStringKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = LabelledRecord(t);
        var p = new LabelledRecordPoint(t - 16, -t);
        o[t + 32] = p.X * 100 + p.Y;
    }

    [GpuDeviceFunction]
    public static int WithOnStructs(int t)
    {
        var s = new WithPlainPoint { X = t - 16, Y = 2 };
        var s2 = s with { Y = -t };
        var r = new WithReadonlyPoint { X = t, Y = 1 };
        var r2 = r with { Y = 8 };
        var n = new WithNestedPoint { Inner = s, Tag = 3 };
        var n2 = n with { Tag = 4 };
        return s.Y * 1000 + s2.Y * 100 + r2.Y + r2.X + n2.Inner.X + n2.Tag;
    }

    [GpuKernel]
    public static void WithExpressionStructKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = WithOnStructs(t);
        var s = new WithPlainPoint { X = t - 16, Y = 2 };
        var s2 = s with { Y = -t };
        var r = new WithReadonlyPoint { X = t, Y = 1 };
        var r2 = r with { Y = 8 };
        var n = new WithNestedPoint { Inner = s, Tag = 3 };
        var n2 = n with { Tag = 4 };
        o[t + 32] = s.Y * 1000 + s2.Y * 100 + r2.Y + r2.X + n2.Inner.X + n2.Tag;
    }

    [GpuDeviceFunction]
    public static int InitializedFields(int t)
    {
        var s = new InitializedFieldsStruct(t - 16);
        var d = new InitializedFieldsStruct();
        InitializedFieldsStruct e = default;
        return s.X * 100 + s.Y * 10 + s.Z + d.X * 1000 + e.X * 10000;
    }

    [GpuKernel]
    public static void StructFieldInitializerKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = InitializedFields(t);
        var s = new InitializedFieldsStruct(t - 16);
        var d = new InitializedFieldsStruct();
        Gpu.SyncThreads();
        InitializedFieldsStruct e = default;
        o[t + 32] = s.X * 100 + s.Y * 10 + s.Z + d.X * 1000 + e.X * 10000;
    }

    // The variable holds non-zero values before the constructor result replaces it, so a field left unassigned shows
    [GpuDeviceFunction]
    public static int AutoDefault(int t)
    {
        var s = new AutoDefaultStruct(1) { B = 99, In = new AutoDefaultInner { A = 7, B = 8 }, L = 5 };
        s = new AutoDefaultStruct(t - 16);
        return s.A + s.B * 1000 + s.In.A * 100 + s.In.B + (int)s.L;
    }

    [GpuKernel]
    public static void AutoDefaultStructKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = AutoDefault(t);
        var s = new AutoDefaultStruct(1) { B = 99, In = new AutoDefaultInner { A = 7, B = 8 }, L = 5 };
        s = new AutoDefaultStruct(t - 16);
        o[t + 32] = s.A + s.B * 1000 + s.In.A * 100 + s.In.B + (int)s.L;
    }

    [GpuDeviceFunction]
    public static int RequiredMembers(int t)
    {
        var a = new RequiredMembersStruct { X = t - 16, Y = 2, Z = 3 };
        var b = new RequiredMembersStruct { X = t, Y = 100 };
        return a.X * 1000 + a.Y * 100 + a.Z + b.X + b.Y + b.Z;
    }

    [GpuKernel]
    public static void RequiredMembersKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = RequiredMembers(t);
        var a = new RequiredMembersStruct { X = t - 16, Y = 2, Z = 3 };
        var b = new RequiredMembersStruct { X = t, Y = 100 };
        o[t + 32] = a.X * 1000 + a.Y * 100 + a.Z + b.X + b.Y + b.Z;
    }

    [GpuDeviceFunction]
    public static int InlineArrayStruct(int t)
    {
        var h = new InlineBufferHolder { Tag = t };
        for (int i = 0; i < 3; i++)
        {
            h.Items[i] = new InlineElement { A = t - 16 + i, B = i * 7 };
        }

        h.Items[1].B += 100;
        return h.Items[0].A * 1000 + h.Items[1].B + h.Items[2].A * 100000 + h.Tag;
    }

    [GpuKernel]
    public static void InlineArrayStructKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = InlineArrayStruct(t);
        var h = new InlineBufferHolder { Tag = t };
        for (int i = 0; i < 3; i++)
        {
            h.Items[i] = new InlineElement { A = t - 16 + i, B = i * 7 };
        }

        h.Items[1].B += 100;
        o[t + 32] = h.Items[0].A * 1000 + h.Items[1].B + h.Items[2].A * 100000 + h.Tag;
    }

    [GpuDeviceFunction]
    public static int StaticAbstract(int t)
    {
        StaticFactoryValue s = StaticFactoryValue.Make(t - 16);
        return s.V + StaticFactoryValue.Id() * 1000;
    }

    [GpuKernel]
    public static void StaticAbstractMemberKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = StaticAbstract(t);
        StaticFactoryValue s = StaticFactoryValue.Make(t - 16);
        o[t + 32] = s.V + StaticFactoryValue.Id() * 1000;
    }

    [GpuDeviceFunction]
    public static int GlobalUsing(int t)
    {
        GlobalAliasPoint p = new GlobalAliasPoint { X = t - 16, Y = 3 };
        return DoubleOf(p.X) + p.Y;
    }

    [GpuKernel]
    public static void GlobalUsingKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = GlobalUsing(t);
        GlobalAliasPoint p = new GlobalAliasPoint { X = t - 16, Y = 3 };
        o[t + 32] = DoubleOf(p.X) + p.Y;
    }

    [GpuDeviceFunction]
    public static int NativeInteger(int t)
    {
        nint n = t - 16;
        n += 3;
        n *= 2;
        nuint u = (nuint)t;
        u <<= 2;
        IntPtr p = (IntPtr)5;
        p += 1;
        nint big = (nint)t << 33;
        big += 5;
        var box = new NativeBox { Value = big };
        return (int)n * 1000 + (int)u + (int)p + (int)(box.Value >> 33) * 100000 + (int)(box.Value & 0xFF);
    }

    [GpuKernel]
    public static void NativeIntegerKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = NativeInteger(t);
        nint n = t - 16;
        n += 3;
        n *= 2;
        nuint u = (nuint)t;
        u <<= 2;
        IntPtr p = (IntPtr)5;
        p += 1;
        nint big = (nint)t << 33;
        big += 5;
        var box = new NativeBox { Value = big };
        o[t + 32] = (int)n * 1000 + (int)u + (int)p + (int)(box.Value >> 33) * 100000 + (int)(box.Value & 0xFF);
    }

    // The parameter and the sum are above 2^32, so a native integer lowered to a 32-bit int gives another value
    [GpuDeviceFunction]
    public static int NativeParameterValue(int t, nint seed)
    {
        nint v = seed + ((nint)t << 33);
        return (int)(v >> 33) * 1000 + (int)((v >> 10) & 0xFFFF);
    }

    [GpuKernel]
    public static void NativeIntegerParameterKernel(int[] o, nint seed)
    {
        int t = ThreadIndex.X;
        o[t] = NativeParameterValue(t, seed);
        nint v = seed + ((nint)t << 33);
        o[t + 32] = (int)(v >> 33) * 1000 + (int)((v >> 10) & 0xFFFF);
    }
}
