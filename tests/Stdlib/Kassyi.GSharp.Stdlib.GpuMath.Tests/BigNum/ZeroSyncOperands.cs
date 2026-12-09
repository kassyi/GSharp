#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The operands of one ModPow call on 64-word buffers: a random full-width odd modulus, a random base below it, the
/// exponent, an empty result, and the value <see cref="BigInteger.ModPow"/> gives. The device buffers are released with
/// the object.
/// </summary>
internal sealed class ZeroSyncOperands : IDisposable
{
    internal const int NumWords = 64;

    private ZeroSyncOperands(
        GpuBigUInt baseValue,
        GpuBigUInt exponent,
        GpuBigUInt modulus,
        GpuBigUInt result,
        BigInteger hostBase,
        BigInteger expected)
    {
        Base = baseValue;
        Exp = exponent;
        Mod = modulus;
        Result = result;
        HostBase = hostBase;
        Expected = expected;
    }

    internal GpuBigUInt Base { get; }

    internal GpuBigUInt Exp { get; }

    internal GpuBigUInt Mod { get; }

    internal GpuBigUInt Result { get; }

    /// <summary>Gets the base as the test drew it on the host, before the upload into <see cref="Base"/>.</summary>
    internal BigInteger HostBase { get; }

    /// <summary>Gets the reference value of <c>Base ^ Exp mod Mod</c>.</summary>
    internal BigInteger Expected { get; }

    /// <summary>
    /// Draws the modulus and then the base from <paramref name="seed"/> and uploads them with
    /// <paramref name="exponent"/> (in <paramref name="expWords"/> words). The modulus has
    /// <paramref name="modulusLeadingZeroBits"/> leading zero bits in its <see cref="NumWords"/> words.
    /// </summary>
    internal static ZeroSyncOperands Create(
        GpuWorkspace workspace, int seed, BigInteger exponent, int expWords, int modulusLeadingZeroBits = 0)
    {
        var random = new Random(seed);
        var modValue = (GenerateFullWidthBigInteger(random, NumWords * 32) >> modulusLeadingZeroBits) | BigInteger.One;
        var baseValue = GenerateFullWidthBigInteger(random, NumWords * 32) % modValue;
        var expected = BigInteger.ModPow(baseValue, exponent, modValue);

        GpuBigUInt gpuBase = default;
        GpuBigUInt gpuExp = default;
        GpuBigUInt gpuMod = default;
        GpuBigUInt gpuResult = default;
        try
        {
            gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, NumWords);
            gpuExp = GpuBigUInt.FromBigInteger(workspace, exponent, expWords);
            gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, NumWords);
            gpuResult = new GpuBigUInt(workspace, NumWords);
            return new ZeroSyncOperands(gpuBase, gpuExp, gpuMod, gpuResult, baseValue, expected);
        }
        catch
        {
            gpuResult.Dispose();
            gpuMod.Dispose();
            gpuExp.Dispose();
            gpuBase.Dispose();
            throw;
        }
    }

    /// <summary>Returns a random number of exactly <paramref name="bits"/> bits (the top bit set).</summary>
    internal static BigInteger GenerateFullWidthBigInteger(Random random, int bits)
    {
        var bytes = new byte[bits / 8 + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        bytes[^2] |= 0x80;
        return new BigInteger(bytes);
    }

    /// <summary>Returns the unsigned number whose little-endian 32-bit words are <paramref name="words"/>.</summary>
    internal static BigInteger FromWords(uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        Buffer.BlockCopy(words, 0, bytes, 0, bytes.Length);
        return new BigInteger(bytes, isUnsigned: true);
    }

    public void Dispose()
    {
        Result.Dispose();
        Mod.Dispose();
        Exp.Dispose();
        Base.Dispose();
    }
}
