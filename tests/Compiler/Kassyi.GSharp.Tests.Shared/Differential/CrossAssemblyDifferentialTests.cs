#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Tests.DeviceLibrary;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests for cross-assembly structs, explicit/packed layouts, functions, operator macros (#711),
/// and barrier-suspending device functions (#433) from <c>Kassyi.GSharp.Tests.DeviceLibrary</c>.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
public class CrossAssemblyDifferentialTests
{
    private const int Rows = 128;

    private static readonly StructElementComparer<SwapPair> s_swapPairComparer = new(
        static (ctx, e, a) =>
        {
            ctx.Field(nameof(SwapPair.A), e.A, a.A);
            ctx.Field(nameof(SwapPair.B), e.B, a.B);
        });

    private static readonly StructElementComparer<PackedPair> s_packedPairComparer = new(
        static (ctx, e, a) =>
        {
            ctx.Field(nameof(PackedPair.Tag), e.Tag, a.Tag);
            ctx.Field(nameof(PackedPair.Value), e.Value, a.Value);
        });

    private static readonly StructElementComparer<Sized> s_sizedComparer = new(
        static (ctx, e, a) => ctx.Field(nameof(Sized.A), e.A, a.A));

    private static readonly StructElementComparer<IntFloatUnion> s_unionComparer = new(
        static (ctx, e, a) =>
        {
            ctx.Field(nameof(IntFloatUnion.Bits), e.Bits, a.Bits);
            ctx.Field(nameof(IntFloatUnion.Tag), e.Tag, a.Tag);
        });

    private static DifferentialCase CreateStructCase(
        Int32TripletLaunch launch,
        string[] columns,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) =>
            {
                var (xs, ys) = DiffValues.Int32Pairs(rng, rows);
                return new DiffBuffers()
                    .In("xs", xs)
                    .In("ys", ys)
                    .Out<int>("r", rows, columns, OutputPolicy.Exact);
            },
            shape: LaunchShape.ForRows(Rows, blockX: 64),
            firstInputName: "xs",
            secondInputName: "ys",
            outputName: "r",
            launchExpression: launchExpression);

    internal static readonly DifferentialCase s_vec2 = CreateStructCase(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyVec2Kernel,
        ["vec2_x", "vec2_y", "vec2_sum"]);

    internal static readonly DifferentialCase s_particle = CreateStructCase(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyParticleKernel,
        ["particle_weight"]);

    internal static readonly DifferentialCase s_scaled = CreateStructCase(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyScaledKernel,
        ["scaled_val"]);

    internal static readonly DifferentialCase s_transitiveStruct = CreateStructCase(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyTransitiveStructKernel,
        ["alpha_inner_v", "alpha_probe"]);

    internal static readonly DifferentialCase s_constantSizedFixedBuffer = CreateStructCase(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyConstantSizedFixedBufferKernel,
        ["items_last", "head", "tail"]);

    internal static readonly DifferentialCase s_float3Functions = CreateStructCase(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyFloat3FunctionsKernel,
        ["length3_sq", "dot3_val"]);

    internal static readonly DifferentialCase s_explicitPackedLayout = CreateStructCase(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyExplicitPackedLayoutKernel,
        ["swap_pair_a", "packed_pair_val"]);

    internal static readonly DifferentialCase s_disposableGuard = CreateStructCase(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyDisposableGuardKernel,
        ["disposed_lib_guard"]);

    internal static readonly DifferentialCase s_functionsAndMacros = DiffCases.Create(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyFunctionsAndMacrosKernel,
        inputs: static (rng, rows) =>
        {
            var (xs, ys) = DiffValues.Int32Pairs(rng, rows);
            return new DiffBuffers()
                .In("xs", xs)
                .In("ys", ys)
                .Out<int>("r", rows, CrossAssemblyDifferentialKernels.FunctionsAndMacrosColumns, OutputPolicy.Exact);
        },
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        firstInputName: "xs",
        secondInputName: "ys",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var ys = b.Get<int>("ys");
            var r = b.Get<int>("r");
            for (int tid = 0; tid < xs.Length; tid++)
            {
                int x = xs[tid];
                int y = ys[tid];
                uint odd = ((uint)x * 2u) | 1u;
                uint mu = LibMath.Mu(odd);
                var pair = new Pair { A = x, B = y };
                int o = tid * 10;

                r[o + 0] = unchecked((int)mu);
                r[o + 1] = unchecked((int)mu);
                r[o + 2] = x + y;
                r[o + 3] = (x * 3) - y;
                r[o + 4] = x * 2;
                r[o + 5] = LibLanguageExports.CombineOverload(x, y);
                r[o + 6] = unchecked((int)LibLanguageExports.CombineOverload((long)x, (long)y));
                r[o + 7] = pair.A + pair.B;
                r[o + 8] = 1;
                r[o + 9] = pair.A - pair.B;
            }
        });

    internal static readonly DifferentialCase s_explicitLayoutArrays = new(
        $"{nameof(CrossAssemblyDifferentialKernels)}.{nameof(CrossAssemblyDifferentialKernels.CrossAssemblyExplicitLayoutArrayKernel)}")
    {
        Shape = LaunchShape.ForRows(Rows, blockX: 64),
        Inputs = static (rng, rows) =>
        {
            var (xs, ys) = DiffValues.Int32Pairs(rng, rows);
            var fs = DiffValues.Single(rng, rows);
            var swaps = new SwapPair[rows];
            var packeds = new PackedPair[rows];
            var sizeds = new Sized[rows];
            var unions = new IntFloatUnion[rows];
            for (int i = 0; i < rows; i++)
            {
                swaps[i] = new SwapPair { A = xs[i], B = ys[i] };
                packeds[i] = new PackedPair { Tag = unchecked((byte)xs[i]), Value = ys[i] };
                sizeds[i] = new Sized { A = xs[i] ^ ys[i] };
                float f = float.IsFinite(fs[i]) ? fs[i] : ((i & 1) == 0 ? 1.5f : -2.25f);
                unions[i] = new IntFloatUnion { Value = f, Tag = ys[i] };
            }

            return new DiffBuffers()
                .In("swaps", swaps, OutputPolicy.Exact, s_swapPairComparer)
                .In("packeds", packeds, OutputPolicy.Exact, s_packedPairComparer)
                .In("sizeds", sizeds, OutputPolicy.Exact, s_sizedComparer)
                .In("unions", unions, OutputPolicy.Exact, s_unionComparer)
                .Out<int>("r", rows, ["swap_combo", "packed_combo", "sized_orig", "union_bits_xor_tag"], OutputPolicy.Exact);
        },
        Launch = static (b, s) => CrossAssemblyDifferentialKernels.LaunchCrossAssemblyExplicitLayoutArrayKernel(
            b.Get<SwapPair>("swaps"),
            b.Get<PackedPair>("packeds"),
            b.Get<Sized>("sizeds"),
            b.Get<IntFloatUnion>("unions"),
            b.Get<int>("r"),
            gridDimX: s.GridX,
            blockDimX: s.BlockX),
        OracleIsLaunch = true,
    };

    // The conversions of the library's ref struct compute their result (2x, 2x + 1), which only its body gives; the
    // consumer's getter and constructor use the conversion too (a place that the analyzer's walk of the kernel misses)
    internal static readonly DifferentialCase s_refStructConversion = DiffCases.Create(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyRefStructConversionKernel,
        inputs: static (rng, rows) =>
        {
            var (xs, ys) = DiffValues.Int32Pairs(rng, rows);
            return new DiffBuffers()
                .In("xs", xs)
                .In("ys", ys)
                .Out<int>("r", rows, CrossAssemblyDifferentialKernels.RefStructConversionColumns, OutputPolicy.Exact);
        },
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        firstInputName: "xs",
        secondInputName: "ys",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var ys = b.Get<int>("ys");
            var r = b.Get<int>("r");
            for (int tid = 0; tid < xs.Length; tid++)
            {
                int x = xs[tid] & 0x3FF;
                int y = ys[tid] & 0x3FF;
                int o = tid * 4;
                r[o + 0] = x * 2;
                r[o + 1] = (x * 2) + 1;
                r[o + 2] = x * 2;
                r[o + 3] = y * 2;
            }
        });

    // Library structs whose getters create each other: one that a library function uses, one that none uses (the form of
    // the issue), one with a field of another recorded struct, a cycle of three, one with a private nested member, and one
    // whose half alone holds a struct that has no record
    internal static readonly DifferentialCase s_structCycle = DiffCases.Create(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyStructCycleKernel,
        inputs: static (rng, rows) =>
        {
            var (xs, ys) = DiffValues.Int32Pairs(rng, rows);
            return new DiffBuffers()
                .In("xs", xs)
                .In("ys", ys)
                .Out<int>("r", rows, CrossAssemblyDifferentialKernels.StructCycleColumns, OutputPolicy.Exact);
        },
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        firstInputName: "xs",
        secondInputName: "ys",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var ys = b.Get<int>("ys");
            var r = b.Get<int>("r");
            for (int tid = 0; tid < xs.Length; tid++)
            {
                int x = xs[tid] & 0x3FF;
                int y = ys[tid] & 0x3FF;
                int o = tid * 6;
                r[o + 0] = x + 2;
                r[o + 1] = (x * 2) + 3;
                r[o + 2] = x + (y * 2);
                r[o + 3] = x + 7;
                r[o + 4] = (x * 2) + 2;
                r[o + 5] = (x + 4) * 3;
            }
        });

    internal static readonly DifferentialCase s_barrierExchange = DiffCases.Create(
        CrossAssemblyDifferentialKernels.LaunchCrossAssemblyBarrierExchangeKernel,
        inputs: static (rng, shape) =>
        {
            var inputs = DiffValues.Int32(rng, shape.Rows);
            return new DiffBuffers()
                .In("inputs", inputs)
                .Out<int>("scratch", shape.Rows, OutputPolicy.Exact)
                .Out<int>("r", shape.Rows, OutputPolicy.Exact);
        },
        shape: LaunchShapes.Grid1D(gridX: 1, blockX: 64, rows: 64),
        firstInputName: "inputs",
        secondInputName: "scratch",
        outputName: "r",
        reference: static (b, s) =>
        {
            var inputs = b.Get<int>("inputs");
            var scratch = b.Get<int>("scratch");
            var r = b.Get<int>("r");
            int blockDim = (int)s.BlockX;
            for (int t = 0; t < blockDim; t++)
            {
                scratch[t] = inputs[t];
            }

            for (int t = 0; t < blockDim; t++)
            {
                int next = scratch[(t + 1) % blockDim];
                r[t] = next + inputs[t];
            }
        });

    [SkippableFact]
    public void CrossAssembly_Vec2Struct_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_vec2);

    [SkippableFact]
    public void CrossAssembly_ParticleStruct_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_particle);

    [SkippableFact]
    public void CrossAssembly_ScaledStruct_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_scaled);

    [SkippableFact]
    public void CrossAssembly_TransitiveStruct_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_transitiveStruct);

    [SkippableFact]
    public void CrossAssembly_ConstantSizedFixedBuffer_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_constantSizedFixedBuffer);

    [SkippableFact]
    public void CrossAssembly_Float3Functions_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_float3Functions);

    [SkippableFact]
    public void CrossAssembly_ExplicitPackedLayout_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_explicitPackedLayout);

    [SkippableFact]
    public void CrossAssembly_DisposableGuard_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_disposableGuard);

    [SkippableFact]
    public void CrossAssembly_FunctionsAndMacros_MatchesTheReferenceOnEveryPath() =>
        DifferentialRunner.Run(s_functionsAndMacros);

    [SkippableFact]
    public void CrossAssembly_ExplicitLayoutArray_MatchesTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_explicitLayoutArrays);

    [SkippableFact]
    public void CrossAssembly_RefStructConversion_MatchesTheReferenceOnEveryPath() =>
        DifferentialRunner.Run(s_refStructConversion);

    [SkippableFact]
    public void CrossAssembly_StructCycle_MatchesTheReferenceOnEveryPath() =>
        DifferentialRunner.Run(s_structCycle);

    [SkippableFact]
    public void CrossAssembly_BarrierExchange_MatchesTheReferenceOnEveryPath() =>
        DifferentialRunner.Run(s_barrierExchange);
}
