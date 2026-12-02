#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests for an <c>in</c> parameter that views the memory of another argument as another type: a write
/// through the other argument shows through the <c>in</c> parameter, as C# defines for a reference, on every path. The
/// same kernels launched with separate variables read their own value.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public sealed class InAliasViewDifferentialTests
{
    private const ulong WideBefore = 0x0000000500000007UL;
    private const ulong WideAfter = 0x0000000500000009UL;

    private static float s_scaleField = 2.0f;

    private static float ScaleProperty => 2.0f;

    private static string KernelName(string kernelMemberName) =>
        DiffKernelNames.Of(typeof(InAliasViewDifferentialKernels), kernelMemberName);

    private static long Bits(float value) => BitConverter.SingleToInt32Bits(value);

    // Bits of 3, 4, 5 and 6: the float after each of the four additions of the loop
    private static long LoopSum() => Bits(3.0f) + Bits(4.0f) + Bits(5.0f) + Bits(6.0f);

    private static DiffBuffers FloatViewBuffers() => new DiffBuffers()
        .Out<long>("observed", 3, OutputPolicy.Exact)
        .Out<float>("final", 1, OutputPolicy.Exact);

    private static void WriteAliasedFloatReference(DiffBuffers b)
    {
        long[] observed = b.Get<long>("observed");
        observed[0] = Bits(1.0f);
        observed[1] = Bits(2.0f);
        observed[2] = LoopSum();
        b.Get<float>("final")[0] = 6.0f;
    }

    // The in value is the int view of the ref float
    internal static readonly DifferentialCase s_viewOfRefFloat = new(
        KernelName(nameof(InAliasViewDifferentialKernels.ViewOfRefFloatKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => FloatViewBuffers(),
        Reference = static (b, _) => WriteAliasedFloatReference(b),
        Launch = static (b, s) =>
        {
            float value = 1.0f;
            ref int bits = ref Unsafe.As<float, int>(ref value);
            InAliasViewDifferentialKernels.LaunchViewOfRefFloatKernel(
                in bits, ref value, b.Get<long>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
            b.Get<float>("final")[0] = value;
        },
    };

    // The same cell through the two fields of an explicit-layout union
    internal static readonly DifferentialCase s_unionView = new(
        KernelName(nameof(InAliasViewDifferentialKernels.ViewOfRefFloatKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => FloatViewBuffers(),
        Reference = static (b, _) => WriteAliasedFloatReference(b),
        Launch = static (b, s) =>
        {
            var union = new DiffIntFloatUnion { Value = 1.0f };
            InAliasViewDifferentialKernels.LaunchViewOfRefFloatKernel(
                in union.Bits, ref union.Value, b.Get<long>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
            b.Get<float>("final")[0] = union.Value;
        },
    };

    // The int view comes from MemoryMarshal.Cast over the span the kernel also gets
    internal static readonly DifferentialCase s_spanView = new(
        KernelName(nameof(InAliasViewDifferentialKernels.ViewOfSpanFloatKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => FloatViewBuffers(),
        Reference = static (b, _) => WriteAliasedFloatReference(b),
        Launch = static (b, s) =>
        {
            float[] data = [1.0f];
            Span<float> span = data;
            ref int bits = ref MemoryMarshal.Cast<float, int>(span)[0];
            InAliasViewDifferentialKernels.LaunchViewOfSpanFloatKernel(
                in bits, span, b.Get<long>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
            b.Get<float>("final")[0] = data[0];
        },
    };

    // An 8-byte view over the two ints of which the kernel writes the first
    internal static readonly DifferentialCase s_wideView = new(
        KernelName(nameof(InAliasViewDifferentialKernels.WideViewOfRefIntKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<ulong>("observed", 2, OutputPolicy.Exact)
            .Out<int>("final", 2, OutputPolicy.Exact),
        Reference = static (b, _) =>
        {
            b.Get<ulong>("observed")[0] = WideBefore;
            b.Get<ulong>("observed")[1] = WideAfter;
            b.Get<int>("final")[0] = 9;
            b.Get<int>("final")[1] = 5;
        },
        Launch = static (b, s) =>
        {
            // On the heap, where an 8-byte view of the pair is aligned
            DiffIntPair[] cell = [new DiffIntPair { First = 7, Second = 5 }];
            ref long wide = ref Unsafe.As<DiffIntPair, long>(ref cell[0]);
            InAliasViewDifferentialKernels.LaunchWideViewOfRefIntKernel(
                in wide, ref cell[0].First, b.Get<ulong>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
            b.Get<int>("final")[0] = cell[0].First;
            b.Get<int>("final")[1] = cell[0].Second;
        },
    };

    private static DiffBuffers HeldElementBuffers() => new DiffBuffers()
        .Out<int>("final", 3, OutputPolicy.Exact);

    // The kernel reads the in value before and after it adds 10 to the element: [11, 1, 11]
    private static void WriteHeldElementReference(DiffBuffers b)
    {
        int[] final = b.Get<int>("final");
        final[0] = 11;
        final[1] = 1;
        final[2] = 11;
    }

    // The in value is the first element of the array a struct argument holds
    internal static readonly DifferentialCase s_heldArrayElement = new(
        KernelName(nameof(InAliasViewDifferentialKernels.HeldArrayElementViewKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => HeldElementBuffers(),
        Reference = static (b, _) => WriteHeldElementReference(b),
        Launch = static (b, s) =>
        {
            int[] data = [1, 2, 3];
            InAliasViewDifferentialKernels.LaunchHeldArrayElementViewKernel(
                in data[0], new DiffDeepBag { Data = data, Tag = 1 }, gridDimX: s.GridX, blockDimX: s.BlockX);
            data.CopyTo(b.Get<int>("final"), 0);
        },
    };

    // The same through a Memory<int> field
    internal static readonly DifferentialCase s_heldMemoryElement = new(
        KernelName(nameof(InAliasViewDifferentialKernels.HeldMemoryElementViewKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => HeldElementBuffers(),
        Reference = static (b, _) => WriteHeldElementReference(b),
        Launch = static (b, s) =>
        {
            int[] data = [1, 2, 3];
            InAliasViewDifferentialKernels.LaunchHeldMemoryElementViewKernel(
                in data[0], new DiffMemoryHolder { Window = data.AsMemory(), Tag = 1 },
                gridDimX: s.GridX, blockDimX: s.BlockX);
            data.CopyTo(b.Get<int>("final"), 0);
        },
    };

    // The same through an ArraySegment<int> field
    internal static readonly DifferentialCase s_heldSegmentElement = new(
        KernelName(nameof(InAliasViewDifferentialKernels.HeldSegmentElementViewKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => HeldElementBuffers(),
        Reference = static (b, _) => WriteHeldElementReference(b),
        Launch = static (b, s) =>
        {
            int[] data = [1, 2, 3];
            InAliasViewDifferentialKernels.LaunchHeldSegmentElementViewKernel(
                in data[0], new DiffSegmentHolder { Window = new ArraySegment<int>(data), Tag = 1 },
                gridDimX: s.GridX, blockDimX: s.BlockX);
            data.CopyTo(b.Get<int>("final"), 0);
        },
    };

    // Two blocks of 64 threads: every thread reads the in value, thread 0 of block 0 writes and reads again
    internal static readonly DifferentialCase s_multiBlockView = new(
        KernelName(nameof(InAliasViewDifferentialKernels.MultiBlockViewOfRefFloatKernel)))
    {
        Shape = LaunchShapes.Grid1D(gridX: 2, blockX: 64),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<long>("observed", 2, OutputPolicy.Exact)
            .Out<int>("allReads", 128, OutputPolicy.Ignore)
            .Out<float>("final", 1, OutputPolicy.Exact),
        Reference = static (b, _) =>
        {
            b.Get<long>("observed")[0] = Bits(1.0f);
            b.Get<long>("observed")[1] = Bits(2.0f);
            b.Get<float>("final")[0] = 2.0f;
        },
        Launch = static (b, s) =>
        {
            float value = 1.0f;
            ref int bits = ref Unsafe.As<float, int>(ref value);
            InAliasViewDifferentialKernels.LaunchMultiBlockViewOfRefFloatKernel(
                in bits, ref value, b.Get<long>("observed"), b.Get<int>("allReads"),
                gridDimX: s.GridX, blockDimX: s.BlockX);
            b.Get<float>("final")[0] = value;
        },
    };

    // The kernels above with separate variables: no alias, so the in value is the one passed

    internal static readonly DifferentialCase s_separateFloat = new(
        KernelName(nameof(InAliasViewDifferentialKernels.ViewOfRefFloatKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => FloatViewBuffers(),
        Reference = static (b, _) =>
        {
            b.Get<long>("observed")[0] = Bits(1.0f);
            b.Get<long>("observed")[1] = Bits(1.0f);
            b.Get<long>("observed")[2] = 4 * Bits(1.0f);
            b.Get<float>("final")[0] = 6.0f;
        },
        Launch = static (b, s) =>
        {
            int bits = BitConverter.SingleToInt32Bits(1.0f);
            float value = 1.0f;
            InAliasViewDifferentialKernels.LaunchViewOfRefFloatKernel(
                bits, ref value, b.Get<long>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
            b.Get<float>("final")[0] = value;
        },
    };

    internal static readonly DifferentialCase s_separateSpan = new(
        KernelName(nameof(InAliasViewDifferentialKernels.ViewOfSpanFloatKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => FloatViewBuffers(),
        Reference = static (b, _) =>
        {
            b.Get<long>("observed")[0] = Bits(1.0f);
            b.Get<long>("observed")[1] = Bits(1.0f);
            b.Get<long>("observed")[2] = 4 * Bits(1.0f);
            b.Get<float>("final")[0] = 6.0f;
        },
        Launch = static (b, s) =>
        {
            int bits = BitConverter.SingleToInt32Bits(1.0f);
            float[] data = [1.0f];
            InAliasViewDifferentialKernels.LaunchViewOfSpanFloatKernel(
                bits, data, b.Get<long>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
            b.Get<float>("final")[0] = data[0];
        },
    };

    internal static readonly DifferentialCase s_separateWide = new(
        KernelName(nameof(InAliasViewDifferentialKernels.WideViewOfRefIntKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<ulong>("observed", 2, OutputPolicy.Exact)
            .Out<int>("final", 1, OutputPolicy.Exact),
        Reference = static (b, _) =>
        {
            b.Get<ulong>("observed")[0] = WideBefore;
            b.Get<ulong>("observed")[1] = WideBefore;
            b.Get<int>("final")[0] = 9;
        },
        Launch = static (b, s) =>
        {
            long wide = (long)WideBefore;
            int first = 7;
            InAliasViewDifferentialKernels.LaunchWideViewOfRefIntKernel(
                wide, ref first, b.Get<ulong>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
            b.Get<int>("final")[0] = first;
        },
    };

    internal static readonly DifferentialCase s_separateHeldElement = new(
        KernelName(nameof(InAliasViewDifferentialKernels.HeldArrayElementViewKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => HeldElementBuffers(),
        Reference = static (b, _) =>
        {
            int[] final = b.Get<int>("final");
            final[0] = 11;
            final[1] = 1;
            final[2] = 1;
        },
        Launch = static (b, s) =>
        {
            int[] data = [1, 2, 3];
            int head = 1;
            InAliasViewDifferentialKernels.LaunchHeldArrayElementViewKernel(
                head, new DiffDeepBag { Data = data, Tag = 1 }, gridDimX: s.GridX, blockDimX: s.BlockX);
            data.CopyTo(b.Get<int>("final"), 0);
        },
    };

    // An int where the kernel takes a long, and a literal: a temporary the kernel never shares with the ref
    internal static readonly DifferentialCase s_convertedArgument = new(
        KernelName(nameof(InAliasViewDifferentialKernels.InWideValueKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<long>("observed", 2, OutputPolicy.Exact),
        Reference = static (b, _) =>
        {
            b.Get<long>("observed")[0] = 5;
            b.Get<long>("observed")[1] = 6;
        },
        Launch = static (b, s) =>
        {
            int five = 5;
            int first = 5;
            InAliasViewDifferentialKernels.LaunchInWideValueKernel(
                five, ref first, b.Get<long>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
        },
    };

    internal static readonly DifferentialCase s_literalArgument = new(
        KernelName(nameof(InAliasViewDifferentialKernels.InWideValueKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<long>("observed", 2, OutputPolicy.Exact),
        Reference = static (b, _) =>
        {
            b.Get<long>("observed")[0] = 5;
            b.Get<long>("observed")[1] = 6;
        },
        Launch = static (b, s) =>
        {
            int first = 5;
            InAliasViewDifferentialKernels.LaunchInWideValueKernel(
                5, ref first, b.Get<long>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
        },
    };

    // Beside a read-only region only: nothing writes what the in value refers to, so it is a plain value
    internal static readonly DifferentialCase s_besideReadOnlySpan = new(
        KernelName(nameof(InAliasViewDifferentialKernels.InBesideReadOnlySpanKernel)))
    {
        Shape = LaunchShapes.Linear(4),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<float>("result", 4, OutputPolicy.Exact),
        Reference = static (b, _) =>
        {
            float[] result = b.Get<float>("result");
            for (int i = 0; i < 4; i++)
            {
                result[i] = (i + 1) * 2.0f;
            }
        },
        Launch = static (b, s) =>
        {
            float scale = 2.0f;
            InAliasViewDifferentialKernels.LaunchInBesideReadOnlySpanKernel(
                scale, new float[] { 1, 2, 3, 4 }, b.Get<float>("result"), gridDimX: s.GridX, blockDimX: s.BlockX);
        },
    };

    internal static readonly DifferentialCase s_besideReadOnlyArray = new(
        KernelName(nameof(InAliasViewDifferentialKernels.InBesideReadOnlyArrayKernel)))
    {
        Shape = LaunchShapes.Linear(4),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<float>("result", 4, OutputPolicy.Exact),
        Reference = static (b, _) =>
        {
            float[] result = b.Get<float>("result");
            for (int i = 0; i < 4; i++)
            {
                result[i] = (i + 1) * 2.0f;
            }
        },
        Launch = static (b, s) =>
        {
            float scale = 2.0f;
            InAliasViewDifferentialKernels.LaunchInBesideReadOnlyArrayKernel(
                scale, new float[] { 1, 2, 3, 4 }, b.Get<float>("result"), gridDimX: s.GridX, blockDimX: s.BlockX);
        },
    };

    // The launcher takes the in parameter as in, and the argument needs no in keyword: a variable, a literal, a property
    // and a field all give the value the kernel scales by
    internal static readonly DifferentialCase s_withoutTheInKeyword = new(
        KernelName(nameof(InAliasViewDifferentialKernels.InBesideReadOnlySpanKernel)))
    {
        Shape = LaunchShapes.Linear(4),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<float>("variable", 4, OutputPolicy.Exact)
            .Out<float>("literal", 4, OutputPolicy.Exact)
            .Out<float>("property", 4, OutputPolicy.Exact)
            .Out<float>("field", 4, OutputPolicy.Exact),
        Reference = static (b, _) =>
        {
            foreach (string name in new[] { "variable", "literal", "property", "field" })
            {
                float[] result = b.Get<float>(name);
                for (int i = 0; i < 4; i++)
                {
                    result[i] = (i + 1) * 2.0f;
                }
            }
        },
        Launch = static (b, s) =>
        {
            float[] data = [1, 2, 3, 4];
            float scale = 2.0f;
            InAliasViewDifferentialKernels.LaunchInBesideReadOnlySpanKernel(
                scale, data, b.Get<float>("variable"), gridDimX: s.GridX, blockDimX: s.BlockX);
            InAliasViewDifferentialKernels.LaunchInBesideReadOnlySpanKernel(
                2.0f, data, b.Get<float>("literal"), gridDimX: s.GridX, blockDimX: s.BlockX);
            InAliasViewDifferentialKernels.LaunchInBesideReadOnlySpanKernel(
                ScaleProperty, data, b.Get<float>("property"), gridDimX: s.GridX, blockDimX: s.BlockX);
            InAliasViewDifferentialKernels.LaunchInBesideReadOnlySpanKernel(
                s_scaleField, data, b.Get<float>("field"), gridDimX: s.GridX, blockDimX: s.BlockX);
        },
    };

    // A kernel that traps with nothing to copy back: every launch throws, none returns before the kernel has run
    internal static readonly DifferentialCase s_trapWithAnInStructAndAnEmptyArray = new(
        KernelName(nameof(InAliasViewDifferentialKernels.InStructDivideBesideEmptyArrayKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers(),
        ExceptionPolicy = ExceptionPolicy.For<DivideByZeroException>(
            DiffPath.Managed | DiffPath.Native | DiffPath.Cuda),
        Launch = static (b, s) =>
        {
            var divisor = new DiffBoolPack { Flag0 = true, Mid = 0, Flag1 = true };
            InAliasViewDifferentialKernels.LaunchInStructDivideBesideEmptyArrayKernel(
                in divisor, [], gridDimX: s.GridX, blockDimX: s.BlockX);
        },
    };

    internal static readonly DifferentialCase s_trapWithAnInScalarAndAnEmptyArray = new(
        KernelName(nameof(InAliasViewDifferentialKernels.InScalarDivideBesideEmptyArrayKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers(),
        ExceptionPolicy = ExceptionPolicy.For<DivideByZeroException>(
            DiffPath.Managed | DiffPath.Native | DiffPath.Cuda),
        Launch = static (b, s) =>
        {
            int divisor = 0;
            InAliasViewDifferentialKernels.LaunchInScalarDivideBesideEmptyArrayKernel(
                in divisor, [], gridDimX: s.GridX, blockDimX: s.BlockX);
        },
    };

    // An 8-byte view that starts 4 bytes into an int array: the device shifts the group so that the view is aligned
    internal static readonly DifferentialCase s_wideViewInsideIntArray = new(
        KernelName(nameof(InAliasViewDifferentialKernels.WideViewOfArrayKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<ulong>("observed", 2, OutputPolicy.Exact)
            .Out<int>("final", 4, OutputPolicy.Exact),
        Reference = static (b, _) =>
        {
            b.Get<ulong>("observed")[0] = 0x0000000300000002UL;
            b.Get<ulong>("observed")[1] = 0x0000000300000009UL;
            int[] final = b.Get<int>("final");
            final[0] = 1;
            final[1] = 9;
            final[2] = 3;
            final[3] = 4;
        },
        Launch = static (b, s) =>
        {
            int[] data = [1, 2, 3, 4];
            ref long wide = ref Unsafe.As<int, long>(ref data[1]);
            InAliasViewDifferentialKernels.LaunchWideViewOfArrayKernel(
                in wide, data, b.Get<ulong>("observed"), gridDimX: s.GridX, blockDimX: s.BlockX);
            data.CopyTo(b.Get<int>("final"), 0);
        },
    };

    // Two 8-byte views four bytes apart: no device address aligns both
    internal static readonly DifferentialCase s_misalignedWideView = new(
        KernelName(nameof(InAliasViewDifferentialKernels.MisalignedWideViewsKernel)))
    {
        Shape = LaunchShapes.SingleThread(),
        Seeds = [0],
        Inputs = static (_, _) => new DiffBuffers()
            .Out<long>("observed", 2, OutputPolicy.Ignore),
        ExceptionPolicy = ExceptionPolicy.For<NotSupportedException>(
            DiffPath.Managed | DiffPath.Native | DiffPath.Cuda,
            messageContains: "not aligned"),
        Launch = static (b, s) =>
        {
            int[] backing = [1, 2, 3, 4, 5, 6];
            ref long wide = ref Unsafe.As<int, long>(ref backing[1]);
            InAliasViewDifferentialKernels.LaunchMisalignedWideViewsKernel(
                in wide, MemoryMarshal.Cast<int, long>(backing.AsSpan(0, 4)), b.Get<long>("observed"),
                gridDimX: s.GridX, blockDimX: s.BlockX);
        },
    };

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InView_OfRefFloat_ReadsTheValueTheKernelWrote() => DifferentialRunner.Run(s_viewOfRefFloat);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InView_OfExplicitLayoutUnion_ReadsTheValueTheKernelWrote() => DifferentialRunner.Run(s_unionView);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InView_OfCastSpan_ReadsTheValueTheKernelWrote() => DifferentialRunner.Run(s_spanView);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InView_EightBytesOverTwoInts_ReadsTheValueTheKernelWrote() => DifferentialRunner.Run(s_wideView);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InView_ElementOfHeldArray_ReadsTheValueTheKernelWrote() => DifferentialRunner.Run(s_heldArrayElement);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InView_ElementOfHeldMemory_ReadsTheValueTheKernelWrote() => DifferentialRunner.Run(s_heldMemoryElement);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InView_ElementOfHeldSegment_ReadsTheValueTheKernelWrote() => DifferentialRunner.Run(s_heldSegmentElement);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InView_TwoBlocks_ThreadZeroReadsTheValueItWrote() => DifferentialRunner.Run(s_multiBlockView);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_SeparateFloat_ReadsItsOwnValue() => DifferentialRunner.Run(s_separateFloat);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_SeparateSpan_ReadsItsOwnValue() => DifferentialRunner.Run(s_separateSpan);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_SeparateWideValue_ReadsItsOwnValue() => DifferentialRunner.Run(s_separateWide);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_SeparateHeldElement_ReadsItsOwnValue() => DifferentialRunner.Run(s_separateHeldElement);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_ConvertedVariable_ReadsTheConvertedValue() => DifferentialRunner.Run(s_convertedArgument);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_Literal_ReadsTheLiteral() => DifferentialRunner.Run(s_literalArgument);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_BesideReadOnlySpan_ScalesTheElements() => DifferentialRunner.Run(s_besideReadOnlySpan);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_ArgumentWithoutTheInKeyword_ScalesByTheGivenValue() =>
        DifferentialRunner.Run(s_withoutTheInKeyword);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_BesideReadOnlyArray_ScalesTheElements() => DifferentialRunner.Run(s_besideReadOnlyArray);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void InStruct_DivisionByZeroBesideAnEmptyArray_EveryLaunchThrows() =>
        DifferentialRunner.Run(s_trapWithAnInStructAndAnEmptyArray);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void InScalar_DivisionByZeroBesideAnEmptyArray_EveryLaunchThrows() =>
        DifferentialRunner.Run(s_trapWithAnInScalarAndAnEmptyArray);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InView_WideViewInsideIntArray_ReadsTheValueTheKernelWrote() =>
        DifferentialRunner.Run(s_wideViewInsideIntArray);

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void InView_TwoWideViewsFourBytesApart_ThrowsNotAligned() => DifferentialRunner.Run(s_misalignedWideView);
}
