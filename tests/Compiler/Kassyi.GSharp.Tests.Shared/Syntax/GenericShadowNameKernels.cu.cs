#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>A struct that lays out differently on CUDA (<c>V</c> at 4 on the host, at 8 on the device), so every construction has a shadow.</summary>
public struct ShadowBox<T> where T : unmanaged
{
    public float A;
    public System.Numerics.Vector2 V;
    public T Extra;
}

/// <summary>A pair of unmanaged values, used as a type argument.</summary>
public struct ShadowPair<TFirst, TSecond>
    where TFirst : unmanaged
    where TSecond : unmanaged
{
    public TFirst First;
    public TSecond Second;
}

/// <summary>A generic struct that declares a struct whose members read its type parameter.</summary>
public struct ShadowParent<T> where T : unmanaged
{
    public System.Numerics.Vector2 V;

    public struct Inner
    {
        public float A;
        public System.Numerics.Vector2 W;
        public T Extra;
    }
}

/// <summary>A generic class that declares a struct: the class adds no shadow of its own, only its type arguments.</summary>
public static class ShadowClassOuter<T> where T : unmanaged
{
    public struct Cell
    {
        public float A;
        public System.Numerics.Vector2 W;
        public T Extra;
    }
}

/// <summary>
/// Kernels whose signatures hold two constructions of one generic type, each with a shadow struct of its own.
/// </summary>
[SkipSnapshotConsistency("Verified by GenericShadowNameTests on the managed path, the native CPU build and CUDA")]
public static partial class GenericShadowNameKernels
{
    // r = [a.V.Y + a.Extra, b.V.Y + b.Extra]
    [GpuKernel]
    public static void TwoConstructionsKernel(float[] r, ShadowBox<int> a, ShadowBox<long> b)
    {
        r[0] = a.V.Y + a.Extra;
        r[1] = b.V.Y + b.Extra;
    }

    // r = [xs[0].V.Y + xs[0].Extra, ys[0].V.Y + ys[0].Extra]
    [GpuKernel]
    public static void NullableArraysKernel(float[] r, ShadowBox<int>?[] xs, ShadowBox<long>?[] ys)
    {
        r[0] = xs[0].HasValue ? xs[0].Value.V.Y + xs[0].Value.Extra : -1f;
        r[1] = ys[0].HasValue ? ys[0].Value.V.Y + ys[0].Value.Extra : -1f;
    }

    // r = [a.W.Y + a.Extra, b.W.Y + b.Extra]
    [GpuKernel]
    public static void NestedInGenericStructKernel(float[] r, ShadowParent<int>.Inner a, ShadowParent<long>.Inner b)
    {
        r[0] = a.W.Y + a.Extra;
        r[1] = b.W.Y + b.Extra;
    }

    // r = [a.W.Y + a.Extra, b.W.Y + b.Extra]
    [GpuKernel]
    public static void NestedInGenericClassKernel(
        float[] r,
        ShadowClassOuter<int>.Cell a,
        ShadowClassOuter<long>.Cell b)
    {
        r[0] = a.W.Y + a.Extra;
        r[1] = b.W.Y + b.Extra;
    }

    // r = [a.Extra.First + a.V.Y, b.Extra.First + b.V.Y]; the pairs swap their arguments
    [GpuKernel]
    public static void SwappedArgumentsKernel(
        float[] r,
        ShadowBox<ShadowPair<int, long>> a,
        ShadowBox<ShadowPair<long, int>> b)
    {
        r[0] = a.Extra.First + a.V.Y;
        r[1] = b.Extra.First + b.V.Y;
    }
}
