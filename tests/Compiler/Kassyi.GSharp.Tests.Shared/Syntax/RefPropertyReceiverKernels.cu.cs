#nullable enable
using Kassyi.GSharp.Core;
#pragma warning disable CS0436 // The compiler assemblies also define UnscopedRefAttribute; the source definition wins
using System.Diagnostics.CodeAnalysis;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>A struct whose ref properties return references to its own fields.</summary>
public struct RefPropertyPair
{
    public int V;
    public int W;

    [UnscopedRef]
    public ref int P => ref V;

    [UnscopedRef]
    public ref int Q => ref W;
}

/// <summary>A ref property as the target of a deconstruction, and a ref getter called on a copied receiver.</summary>
public static partial class RefPropertyReceiverKernels
{
    [GpuKernel]
    public static void DeconstructionFirstTargetKernel(int[] data, int[] o)
    {
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.Index = 0;
        int x;
        (holder.Next, x) = (holder.Index, 5);
        o[0] = holder.Index;
        o[1] = x;
    }

    [GpuKernel]
    public static void DeconstructionSecondTargetKernel(int[] data, int[] o)
    {
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.Index = 0;
        int x;
        (x, holder.Next) = (holder.Index, 7);
        o[0] = holder.Index;
        o[1] = x;
    }

    [GpuKernel]
    public static void DeconstructionBothReadsKernel(int[] data, int[] o)
    {
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.Index = 0;
        int y;
        (holder.Next, y) = (holder.Index + 10, holder.Index);
        o[0] = holder.Index;
        o[1] = y;
    }

    [GpuKernel]
    public static void InReceiverReferenceKernel(int[] o)
    {
        RefPropertyPair pair = default;
        pair.V = 1;
        pair.W = 2;
        o[0] = ViaIn(in pair);
        o[1] = pair.V;
        o[2] = pair.W;
    }

    // C# calls each getter on its own copy of the in parameter, which lives to the end of the method
    [GpuDeviceFunction]
    public static int ViaIn(in RefPropertyPair pair)
    {
        int v = (pair.P += 5);
        ref int r1 = ref pair.P;
        ref int r2 = ref pair.Q;
        r1 += 7;
        r2 += 100;
        return v * 1000000 + r1 * 1000 + r2;
    }

    [GpuKernel]
    public static void InReceiverStepKernel(int[] o)
    {
        RefPropertyPair pair = default;
        pair.V = 1;
        pair.W = 2;
        o[0] = StepViaIn(in pair);
        o[1] = pair.V;
    }

    [GpuDeviceFunction]
    public static int StepViaIn(in RefPropertyPair pair)
    {
        pair.P++;
        pair.P += 10;
        return pair.P;
    }
}
