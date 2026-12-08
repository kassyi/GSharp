using System.Numerics;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Builds the <see cref="NttLevelLength"/> of a product that runs at a shorter length than the twiddle table it reads.
/// </summary>
internal static class NttLevelLengths
{
    /// <summary>
    /// The level of length <paramref name="length"/> over the table of <paramref name="tableLength"/> points: the shift
    /// is <c>log2(tableLength / length)</c> and each inverse length is <c>1 / length</c> modulo its own NTT prime,
    /// computed here once so that no device thread divides.
    /// </summary>
    /// <param name="tableLength">The power-of-two length of the twiddle table.</param>
    /// <param name="length">The power-of-two length of the transform, from 2 up to <paramref name="tableLength"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A length is not a power of two, <paramref name="length"/> is below 2, or it is above
    /// <paramref name="tableLength"/>.
    /// </exception>
    public static NttLevelLength Create(int tableLength, int length)
    {
        if (!BitOperations.IsPow2(tableLength))
        {
            throw new ArgumentOutOfRangeException(
                nameof(tableLength), tableLength, "The table length is not a power of two.");
        }

        if (length < 2 || !BitOperations.IsPow2(length) || length > tableLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(length), length, "The length is not a power of two from 2 up to the table length.");
        }

        var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
        return new NttLevelLength
        {
            Length = length,
            TwiddleShift = BitOperations.Log2((uint)tableLength) - BitOperations.Log2((uint)length),
            InverseLength1 = primes[0].InverseOfLength(length),
            InverseLength2 = primes[1].InverseOfLength(length),
            InverseLength3 = primes[2].InverseOfLength(length)
        };
    }
}
