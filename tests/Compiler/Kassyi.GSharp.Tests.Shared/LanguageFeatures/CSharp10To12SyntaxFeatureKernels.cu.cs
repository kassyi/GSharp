#nullable enable
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;
using AliasInt = int;
using AliasArray = int[];
using AliasNullable = int?;
using AliasPoint = Kassyi.GSharp.Tests.Shared.LanguageFeatures.AliasedPoint;
using unsafe AliasPointer = int*;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

[AttributeUsage(AttributeTargets.All)]
public sealed class MarkerAttribute : Attribute;

[AttributeUsage(AttributeTargets.All)]
public sealed class GenericMarkerAttribute<T>(T value) : Attribute
{
    public T Value { get; } = value;
}

[AttributeUsage(AttributeTargets.All)]
public sealed class ParameterNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public struct AliasedPoint
{
    public int X;

    public int Y;
}

public struct NameofCounter
{
    public int[] Items;

    public int Count;
}

public struct EmptyTask;

// The builder is only named by the attribute; the kernel never awaits, so nothing calls it
public struct EmptyTaskBuilder
{
    public EmptyTask Task => default;

    public static EmptyTaskBuilder Create() => default;

    public void Start<TStateMachine>(ref TStateMachine stateMachine)
        where TStateMachine : IAsyncStateMachine => stateMachine.MoveNext();

    public void SetStateMachine(IAsyncStateMachine stateMachine)
    {
    }

    public void SetResult()
    {
    }

    public void SetException(Exception exception)
    {
    }

    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion
        where TStateMachine : IAsyncStateMachine
    {
    }

    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion
        where TStateMachine : IAsyncStateMachine
    {
    }
}

public static unsafe partial class CSharp10To12SyntaxFeatureKernels
{
    private const string Prefix = "ab";
    private const string Joined = $"{Prefix}cde";
    private const string Split = $"{
        Prefix
    }{
        "c"}!";
    private const string RawInterpolated = $$"""{{Prefix}}z""";

    [GpuDeviceFunction]
    public static int Twice(int x) => x * 2;

    [GpuDeviceFunction]
    public static int LengthOf(string s) => s.Length * 1000 + s[1];

    [GpuDeviceFunction]
    public static int LambdaNaturalType(int t)
    {
        var f = (int x) => x * 2 - 1;
        var g = (int x, int y) => x - y;
        var h = () => t + 100;
        return f(t - 16) * 1000 + g(t, 3) + h();
    }

    [GpuKernel]
    public static void LambdaNaturalTypeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = LambdaNaturalType(t);
        var f = (int x) => x * 2 - 1;
        var g = (int x, int y) => x - y;
        var h = () => t + 100;
        Gpu.SyncThreads();
        o[t + 32] = f(t - 16) * 1000 + g(t, 3) + h();
    }

    [GpuDeviceFunction]
    public static int MethodGroupNaturalType(int t)
    {
        var f = Twice;
        Func<int, int> g = Twice;
        return f(t - 16) * 1000 + g(t);
    }

    [GpuKernel]
    public static void MethodGroupNaturalTypeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = MethodGroupNaturalType(t);
        var f = Twice;
        Func<int, int> g = Twice;
        o[t + 32] = f(t - 16) * 1000 + g(t);
    }

    [GpuDeviceFunction]
    public static int LambdaAttributes(int t)
    {
        var f = [Marker] (int x) => x + 1;
        var g = ([Marker] int x) => x * 2;
        var h = [return: Marker] (int x) => x - 3;
        return f(t - 16) * 1000 + g(t) + h(t);
    }

    [GpuKernel]
    public static void LambdaAttributesKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = LambdaAttributes(t);
        var f = [Marker] (int x) => x + 1;
        var g = ([Marker] int x) => x * 2;
        var h = [return: Marker] (int x) => x - 3;
        o[t + 32] = f(t - 16) * 1000 + g(t) + h(t);
    }

    [GpuDeviceFunction]
    public static int LambdaReturnType(int t)
    {
        var f = long (int x) => x * 3000000000L;
        Func<int, long> g = long (int x) => x + 1;
        var h = int? (int x) => x > 0 ? x : null;
        return (int)(f(t - 16) / 1000000000L) + (int)g(t) + (h(t - 16) ?? -1000);
    }

    [GpuKernel]
    public static void LambdaReturnTypeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = LambdaReturnType(t);
        var f = long (int x) => x * 3000000000L;
        Func<int, long> g = long (int x) => x + 1;
        var h = int? (int x) => x > 0 ? x : null;
        o[t + 32] = (int)(f(t - 16) / 1000000000L) + (int)g(t) + (h(t - 16) ?? -1000);
    }

    [GpuDeviceFunction]
    public static int LambdaDefaultParameter(int t)
    {
        var f = (int x, int y = 5) => x * 1000 + y;
        var g = (int x = -3) => x + 1;
        return f(t - 16) + f(t, 2) * 7 + g() + g(t);
    }

    [GpuKernel]
    public static void LambdaDefaultParameterKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = LambdaDefaultParameter(t);
        var f = (int x, int y = 5) => x * 1000 + y;
        var g = (int x = -3) => x + 1;
        o[t + 32] = f(t - 16) + f(t, 2) * 7 + g() + g(t);
    }

    [GpuDeviceFunction]
    public static int ConstantStrings(int t) =>
        Joined.Length * 1000 + LengthOf(Joined) * 100 + Joined[2] + LengthOf(Split) + LengthOf(RawInterpolated) + t;

    [GpuKernel]
    public static void ConstantStringsKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = ConstantStrings(t);
        o[t + 32] = Joined.Length * 1000 + LengthOf(Joined) * 100 + Joined[2] + LengthOf(Split) + LengthOf(RawInterpolated) + t;
    }

    // The closing delimiter of the multi-line literals sits in column 0, so the generated files stay left-aligned
    [GpuDeviceFunction]
    public static int RawStrings(int t) =>
        LengthOf("""a"b""") + LengthOf("""
ab
cd
""") + t;

    [GpuKernel]
    public static void RawStringLiteralKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = RawStrings(t);
        o[t + 32] = LengthOf("""a"b""") + LengthOf("""
ab
cd
""") + t;
    }

    [GpuDeviceFunction]
    public static int ArgumentText(int v, [CallerArgumentExpression(nameof(v))] string expression = "") =>
        expression.Length * 1000 + v;

    [GpuDeviceFunction]
    public static int CallerArgument(int t) => ArgumentText(t * 2 + 1) + ArgumentText(t);

    [GpuKernel]
    public static void CallerArgumentExpressionKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = CallerArgument(t);
        o[t + 32] = ArgumentText(t * 2 + 1) + ArgumentText(t);
    }

    [GpuDeviceFunction]
    public static int MixedDeconstruction(int t)
    {
        int a = 0;
        (a, var b) = (t - 16, t * 2);
        (var c, a) = (a + 1, t + 5);
        (int d, int e) = (a, b);
        return a * 1000 + b * 100 + c * 10 + d + e;
    }

    [GpuKernel]
    public static void MixedDeconstructionKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = MixedDeconstruction(t);
        int a = 0;
        (a, var b) = (t - 16, t * 2);
        (var c, a) = (a + 1, t + 5);
        (int d, int e) = (a, b);
        o[t + 32] = a * 1000 + b * 100 + c * 10 + d + e;
    }

    [GpuDeviceFunction]
    public static int AsyncMethodBuilderValue(int t) => t;

    [GpuDeviceFunction]
    [AsyncMethodBuilder(typeof(EmptyTaskBuilder))]
    public static async EmptyTask WithBuilder(int t)
    {
    }

    [GpuKernel]
    public static void AsyncMethodBuilderKernel(int[] o)
    {
        int t = ThreadIndex.X;
        WithBuilder(t);
        o[t] = t;
        o[t + 32] = t;
    }

    [GpuDeviceFunction]
    public static int LineDirectives(int t)
    {
        int r = t - 16;
#line (1, 1) - (1, 20) 5 "MappedFile.cs"
        r = r * 2 + 1;
#line hidden
        r = r - 3;
#line default
        return r;
    }

    [GpuKernel]
    public static void LineDirectiveKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = LineDirectives(t);
        int r = t - 16;
#line (1, 1) - (1, 20) 5 "MappedFile.cs"
        r = r * 2 + 1;
#line hidden
        r = r - 3;
#line default
        o[t + 32] = r;
    }

    [GpuDeviceFunction]
    public static int SumScoped(scoped Span<int> s)
    {
        int r = 0;
        for (int i = 0; i < s.Length; i++)
        {
            r += s[i];
        }

        return r;
    }

    [GpuDeviceFunction]
    public static int IncrementScoped(scoped ref int x)
    {
        x += 1;
        return x;
    }

    [GpuDeviceFunction]
    public static int ScopedParameters(int t)
    {
        Span<int> s = stackalloc int[3] { t - 16, 2, 3 };
        ref int first = ref s[0];
        first += 100;
        int v = t;
        return SumScoped(s) * 1000 + IncrementScoped(ref v) + IncrementScoped(ref first);
    }

    [GpuKernel]
    public static void ScopedParameterKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = ScopedParameters(t);
        Span<int> s = stackalloc int[3] { t - 16, 2, 3 };
        ref int first = ref s[0];
        first += 100;
        int v = t;
        o[t + 32] = SumScoped(s) * 1000 + IncrementScoped(ref v) + IncrementScoped(ref first);
    }

    [GpuDeviceFunction]
    [GenericMarker<string>("device")]
    public static int GenericAttribute(int t)
    {
        var s = new AliasedPoint { X = t - 16 };
        return s.X * 2;
    }

    [GpuKernel]
    [GenericMarker<long>(5L)]
    public static void GenericAttributeKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = GenericAttribute(t);
        var s = new AliasedPoint { X = t - 16 };
        o[t + 32] = s.X * 2;
    }

    [GpuDeviceFunction]
    [ParameterName(nameof(v))]
    public static int NameofParameter(int v) => v * 2 + nameof(v).Length;

    [GpuDeviceFunction]
    public static int Nameof(int t) =>
        NameofParameter(t - 16) + nameof(NameofCounter.Items.Length).Length * 1000 + LengthOf(nameof(NameofCounter.Count)) * 100;

    [GpuKernel]
    [ParameterName(nameof(o))]
    public static void NameofKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = Nameof(t);
        o[t + 32] = NameofParameter(t - 16) + nameof(NameofCounter.Items.Length).Length * 1000 + LengthOf(nameof(NameofCounter.Count)) * 100;
    }

    [GpuDeviceFunction]
    public static int UsingAlias(int t)
    {
        AliasInt x = t - 16;
        AliasArray a = [x, 2, 3];
        AliasNullable n = t % 2 == 0 ? x : null;
        AliasPoint p = new AliasPoint { X = a[0], Y = a[1] };
        return p.X * 1000 + p.Y * 100 + (n ?? 7) + a.Length;
    }

    [GpuKernel]
    public static void UsingAliasKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = UsingAlias(t);
        AliasInt x = t - 16;
        AliasArray a = [x, 2, 3];
        AliasNullable n = t % 2 == 0 ? x : null;
        AliasPoint p = new AliasPoint { X = a[0], Y = a[1] };
        o[t + 32] = p.X * 1000 + p.Y * 100 + (n ?? 7) + a.Length;
    }

    [GpuDeviceFunction]
    public static int UsingPointerAlias(int t)
    {
        int* buf = stackalloc int[4];
        buf[0] = t - 16;
        buf[3] = 9;
        AliasPointer p = buf;
        p += 3;
        return *p * 1000 + p[-3];
    }

    [GpuKernel]
    public static void UsingPointerAliasKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = UsingPointerAlias(t);
        int* buf = stackalloc int[4];
        buf[0] = t - 16;
        buf[3] = 9;
        AliasPointer p = buf;
        p += 3;
        o[t + 32] = *p * 1000 + p[-3];
    }

    [GpuDeviceFunction]
    public static int SumReadOnly(ReadOnlySpan<int> s)
    {
        int r = 0;
        foreach (int x in s)
        {
            r += x;
        }

        return r;
    }

    [GpuDeviceFunction]
    public static int CollectionExpressions(int t)
    {
        int[] a = [t - 16, -t, 0, int.MinValue];
        int[] b = [1];
        Span<int> s = [t - 16, 2, 3];
        s[1] = 9;
        ReadOnlySpan<int> ro = [t, int.MaxValue, 5];
        return a[0] * 1000 + a[1] + a.Length * 100000 + b[0] + (a[3] < 0 ? 7 : 0)
            + s[0] * 13 + s[1] + s.Length * 17 + ro[2] + SumReadOnly([t, 1, 2]) * 7 + SumReadOnly(s);
    }

    [GpuKernel]
    public static void CollectionExpressionKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = CollectionExpressions(t);
        int[] a = [t - 16, -t, 0, int.MinValue];
        int[] b = [1];
        Span<int> s = [t - 16, 2, 3];
        s[1] = 9;
        ReadOnlySpan<int> ro = [t, int.MaxValue, 5];
        o[t + 32] = a[0] * 1000 + a[1] + a.Length * 100000 + b[0] + (a[3] < 0 ? 7 : 0)
            + s[0] * 13 + s[1] + s.Length * 17 + ro[2] + SumReadOnly([t, 1, 2]) * 7 + SumReadOnly(s);
    }

    [GpuDeviceFunction]
    public static int EmptyCollectionExpressions(int t)
    {
        Span<int> e = [];
        ReadOnlySpan<int> r = [];
        return e.Length * 100 + r.Length * 10 + t;
    }

    [GpuKernel]
    public static void EmptySpanCollectionKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = EmptyCollectionExpressions(t);
        Span<int> e = [];
        ReadOnlySpan<int> r = [];
        o[t + 32] = e.Length * 100 + r.Length * 10 + t;
    }

    [GpuDeviceFunction]
    public static int ReadValue(ref readonly int v) => v + 1;

    [GpuDeviceFunction]
    public static int ReadPoint(ref readonly AliasedPoint s) => s.X * 1000 + s.Y;

    [GpuDeviceFunction]
    public static int RefReadonlyParameters(int t)
    {
        int x = t - 16;
        var s = new AliasedPoint { X = x, Y = 4 };
        int[] arr = [x, 2];
        return ReadValue(ref x) + ReadValue(in x) * 10 + ReadPoint(ref s) * 100 + ReadValue(ref arr[1]) * 100000;
    }

    [GpuKernel]
    public static void RefReadonlyParameterKernel(int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = RefReadonlyParameters(t);
        int x = t - 16;
        var s = new AliasedPoint { X = x, Y = 4 };
        Gpu.SyncThreads();
        int[] arr = [x, 2];
        o[t + 32] = ReadValue(ref x) + ReadValue(in x) * 10 + ReadPoint(ref s) * 100 + ReadValue(ref arr[1]) * 100000;
    }

    [GpuKernel]
    public static void RefReadonlyKernelParameterKernel(int[] o, ref readonly int seed)
    {
        int t = ThreadIndex.X;
        o[t] = seed + t - 16;
        o[t + 32] = seed + t - 16;
    }
}
