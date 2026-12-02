// ReSharper disable All

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

/// <summary>
/// 32-bit NTT prime moduli (<c>k * 2^25 + 1</c>), Barrett reduction constants, Garner CRT3 constants, and modular
/// arithmetic device functions.
/// </summary>
[SkipSnapshotConsistency("Tested in separate suites or WIP")]
[ExcludeFromCodeCoverage]
public static partial class NttPrimeArithmetic
{
    public const uint Prime1 = 4194304001u; // 125 * 2^25 + 1
    public const uint NttG1 = 3u;
    public const ulong BarrettMagic1 = 4398046510UL;

    public const uint Prime2 = 2717908993u; // 81 * 2^25 + 1
    public const uint NttG2 = 5u;
    public const ulong BarrettMagic2 = 6787108810UL;

    public const uint Prime3 = 2113929217u; // 63 * 2^25 + 1
    public const uint NttG3 = 5u;
    public const ulong BarrettMagic3 = 8726282755UL;

    // Division-free 3-prime Garner CRT constants (M = P1 * P2 * P3 ~ 2^94.28)
    public const uint Prime1InvModPrime2 = 1050101200u;
    public const uint Prime1Prime2InvModPrime3 = 733056103u;
    public const uint Prime1ModPrime3 = 2080374784u; // Prime1 % Prime3
    public const ulong Prime1TimesPrime2 = 11399736563693780993UL; // (ulong)Prime1 * Prime2

    /// <summary>Pairs a 32-bit NTT prime modulus with its 64-bit Barrett reduction constant <c>floor(2^64 / P)</c>.</summary>
    public struct NttPrimeModulus
    {
        public uint P;
        public ulong Pm;
    }

    /// <summary>
    /// Rebuilds the 96-bit value <c>x = v1 + P1 * k12 + P1 * P2 * k3</c> of a three-prime Garner reconstruction from
    /// the residues of one convolution coefficient.
    /// </summary>
    /// <remarks>
    /// The residues are those of the coefficient itself: a caller that holds inverse-transform output multiplies each
    /// by the inverse of the transform length modulo its own prime first.
    /// </remarks>
    /// <param name="residue1">The coefficient modulo <see cref="Prime1"/>, below <see cref="Prime1"/>.</param>
    /// <param name="residue2">The coefficient modulo <see cref="Prime2"/>, below <see cref="Prime2"/>.</param>
    /// <param name="residue3">The coefficient modulo <see cref="Prime3"/>, below <see cref="Prime3"/>.</param>
    /// <param name="low">Bits 0 to 31 of the value.</param>
    /// <param name="middle">Bits 32 to 63 of the value.</param>
    /// <param name="high">Bits 64 to 95 of the value; below 2^31 because the value is below <c>P1 * P2 * P3</c>.</param>
    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReconstructCrt3(
        uint residue1, uint residue2, uint residue3,
        out uint low, out uint middle, out uint high)
    {
        uint v1 = residue1;
        uint v2 = residue2;
        uint v3 = residue3;

        uint v1Mod2 = v1 >= Prime2 ? v1 - Prime2 : v1;
        uint diff12 = ModSub(v2, v1Mod2, Prime2);
        uint k12 = ModMulBarrett(diff12, Prime1InvModPrime2, Prime2, BarrettMagic2);
        ulong x12 = (ulong)v1 + (ulong)Prime1 * (ulong)k12;

        uint v1Mod3 = v1 >= Prime3 ? v1 - Prime3 : v1;
        uint k12Mod3 = k12 >= Prime3 ? k12 - Prime3 : k12;
        uint term3 = ModMulBarrett(Prime1ModPrime3, k12Mod3, Prime3, BarrettMagic3);
        uint x12Mod3 = ModAdd(v1Mod3, term3, Prime3);
        uint diff3 = ModSub(v3, x12Mod3, Prime3);
        uint k3 = ModMulBarrett(diff3, Prime1Prime2InvModPrime3, Prime3, BarrettMagic3);

        ulong p1p2Const = Prime1TimesPrime2;
        ulong k3Wide = (ulong)k3;
        ulong prodLo = p1p2Const * k3Wide;
        ulong prodHi = 0UL;
        Gpu.InlinePtx(
            $"asm volatile(\"mul.hi.u64 %0, %1, %2;\" : \"=l\"({prodHi}) : \"l\"({p1p2Const}), \"l\"({k3Wide}));");

        ulong cLo = x12 + prodLo;
        high = (uint)prodHi + (cLo < x12 ? 1u : 0u);
        low = (uint)(cLo & 0xFFFFFFFFUL);
        middle = (uint)(cLo >> 32);
    }

    /// <summary>Reduces a 32-bit word modulo one of the three NTT primes.</summary>
    /// <remarks>
    /// Two conditional subtractions suffice for <see cref="Prime1"/>, <see cref="Prime2"/> and <see cref="Prime3"/>:
    /// each is above 2^32 / 3, so <c>3 * P &gt; 2^32 &gt; word</c> and the word is below <c>3 * P</c>; two subtractions
    /// of <c>P</c> bring it below <c>P</c>. <see cref="Prime1"/> and <see cref="Prime2"/> need only one because every
    /// word is below <c>2 * P</c>, but <see cref="Prime3"/> needs both: <c>2 * P3 = 0xFC000002</c> is below some words.
    /// The compare of the second subtraction compares the value left by the first, never the original word.
    /// </remarks>
    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ReduceWord(uint word, uint primeModulus)
    {
        uint reduced = word >= primeModulus ? word - primeModulus : word;
        return reduced >= primeModulus ? reduced - primeModulus : reduced;
    }

    /// <summary>
    /// The modulus and Barrett constant of the <paramref name="residue"/>-th NTT prime: 0 is <see cref="Prime1"/>, 1
    /// is <see cref="Prime2"/>, and any other value is <see cref="Prime3"/>.
    /// </summary>
    /// <remarks>
    /// The residue columns of a mega-kernel transform are one per prime in this order. The mega-kernels pass the same
    /// residue to every thread of a block, so the three-way choice does not diverge within a warp.
    /// </remarks>
    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static NttPrimeModulus PrimeModulusAt(int residue)
    {
        var modulus = new NttPrimeModulus { P = Prime1, Pm = BarrettMagic1 };
        if (residue == 1)
        {
            modulus.P = Prime2;
            modulus.Pm = BarrettMagic2;
        }
        else if (residue != 0)
        {
            modulus.P = Prime3;
            modulus.Pm = BarrettMagic3;
        }

        return modulus;
    }

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ModAdd(uint operandA, uint operandB, uint primeModulus)
    {
        if (operandA >= primeModulus - operandB)
        {
            return operandA - (primeModulus - operandB);
        }

        return operandA + operandB;
    }

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ModSub(uint operandA, uint operandB, uint primeModulus)
    {
        var result = operandA - operandB;
        if (operandA < operandB)
        {
            result += primeModulus;
        }

        return result;
    }

    // ReSharper disable once ConditionIsAlwaysTrueOrFalse -- Variables are modified via inline PTX assembly which ReSharper cannot detect
    // ReSharper disable once UselessBinaryOperation -- Variables are modified via inline PTX assembly which ReSharper cannot detect
    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ModMulBarrett(uint operandA, uint operandB, uint primeModulus, ulong barrettMagic)
    {
        ulong product = 0;
        Gpu.InlinePtx(
            $"asm volatile(\"mul.wide.u32 %0, %1, %2;\" : \"=l\"({product}) : \"r\"({operandA}), \"r\"({operandB}));");

        ulong quotient = 0;
        Gpu.InlinePtx(
            $"asm volatile(\"mul.hi.u64 %0, %1, %2;\" : \"=l\"({quotient}) : \"l\"({product}), \"l\"({barrettMagic}));");

        var remainder = product - quotient * primeModulus;
        if (remainder >= primeModulus)
        {
            remainder -= primeModulus;
        }

        return (uint)remainder;
    }
    // ReSharper restore ConditionIsAlwaysTrueOrFalse
    // ReSharper restore UselessBinaryOperation

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ModMul(uint operandA, uint operandB, NttPrimeModulus modulus) =>
        ModMulBarrett(operandA, operandB, modulus.P, modulus.Pm);

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ModMul1(uint operandA, uint operandB) =>
        ModMulBarrett(operandA, operandB, Prime1, BarrettMagic1);

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ModMul2(uint operandA, uint operandB) =>
        ModMulBarrett(operandA, operandB, Prime2, BarrettMagic2);

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ModMul3(uint operandA, uint operandB) =>
        ModMulBarrett(operandA, operandB, Prime3, BarrettMagic3);

    // ReSharper disable once ConditionIsAlwaysTrueOrFalse -- Variables are modified via inline PTX assembly
    // ReSharper disable once UselessBinaryOperation -- Variables are modified via inline PTX assembly
    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ModReduce64Barrett(ulong value, uint primeModulus, ulong barrettMagic)
    {
        ulong quotient = 0UL;
        Gpu.InlinePtx(
            $"asm volatile(\"mul.hi.u64 %0, %1, %2;\" : \"=l\"({quotient}) : \"l\"({value}), \"l\"({barrettMagic}));");

        ulong remainder = value - quotient * primeModulus;
        if (remainder >= primeModulus)
        {
            remainder -= primeModulus;
        }

        return (uint)remainder;
    }

    [GpuDeviceFunction]
    public static uint ModPow(uint baseValue, uint exponent, uint primeModulus, ulong barrettMagic)
    {
        uint result = 1;
        baseValue = baseValue % primeModulus;
        while (exponent > 0)
        {
            if ((exponent & 1) != 0)
            {
                result = ModMulBarrett(result, baseValue, primeModulus, barrettMagic);
            }

            baseValue = ModMulBarrett(baseValue, baseValue, primeModulus, barrettMagic);
            exponent >>= 1;
        }

        return result;
    }

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ModPow(uint baseValue, uint exponent, NttPrimeModulus modulus) =>
        ModPow(baseValue, exponent, modulus.P, modulus.Pm);
}

