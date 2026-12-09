namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The parts of a Barrett reduction that works on <c>n</c> words (#2132): the normalized modulus and its exact
/// reciprocal, and the correction of the remainder. Nothing calls them from a modular exponentiation yet.
/// </summary>
/// <remarks>
/// With <c>β = 2^32</c>, <c>M = modulus &lt;&lt; lz</c> (top bit set) and <c>r = floor(β^(2n) / M)</c> (<c>n + 1</c> words),
/// one reduction of <c>a &lt; M·β^n</c> takes <c>h</c> = the top <c>n + 1</c> words of <c>a</c>, <c>q</c> = words
/// <c>n + 1</c> and up of <c>h·r</c> and the remainder <c>a - q·M</c>, which lies in <c>[0, 3M)</c>. The correction
/// brings that remainder into <c>[0, M)</c>.
/// </remarks>
internal static class NWordBarrett
{
    private const int CorrectionBlockSize = 1024;

    /// <summary>
    /// Computes the normalized modulus <c>M = modulus &lt;&lt; lz</c> and <c>r = floor(β^(2n) / M)</c> for a modulus of
    /// <c>n</c> words.
    /// </summary>
    /// <param name="modulus">The modulus, at least 1, in <c>n</c> words. The constants are allocated in its workspace,
    /// so that they share its stream.</param>
    /// <returns>The constants; the caller disposes them.</returns>
    /// <exception cref="DivideByZeroException">The modulus is zero.</exception>
    /// <remarks>
    /// <c>r</c> is exact: the reciprocal kernel corrects its Newton estimate into <c>[0, M)</c> of remainder, whatever the
    /// precision of the estimate, and reports a failure at the next read of the stream. For <c>M = 2^(32n-1)</c>
    /// (a power of two) <c>r = 2·β^n</c> exactly, which <c>n + 1</c> words hold. Reads the bit length of the modulus
    /// (one host read).
    /// </remarks>
    internal static NWordBarrettConstants ComputeConstants(GpuBigUInt modulus)
    {
        var workspace = modulus.Workspace;
        var n = modulus.NumWords;
        var modulusBits = GpuBigIntDivRem.GetActualBits(modulus);
        if (modulusBits == 0)
        {
            throw new DivideByZeroException();
        }

        var leadingZeroBits = n * BigIntWidths.BitsPerWord - modulusBits;
        var normalized = new GpuBigUInt(workspace, n);
        GpuBigUInt reciprocal = default;
        try
        {
            // lz is the count of leading zero bits of the modulus in its n words: only zero bits are shifted out.
            GpuBigIntMath.ShiftLeftUnchecked(modulus, leadingZeroBits, normalized);

            // 2^T >= 4M for T = 64n, and floor(2^T / M) <= 2·β^n for M >= 2^(32n-1): n + 1 words, the rest are 0.
            reciprocal = new GpuBigUInt(workspace, n + 1);
            using var estimate = new GpuBigUInt(workspace, 2 * n + 1);
            GpuBigIntDivRem.Reciprocal(normalized, estimate, 2 * n * BigIntWidths.BitsPerWord);
            reciprocal.CopyFrom(estimate, numWords: n + 1);
            return new NWordBarrettConstants(normalized, reciprocal, leadingZeroBits);
        }
        catch
        {
            reciprocal.Dispose();
            normalized.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Moves <paramref name="remainder"/> into <c>[0, modulus)</c> by subtracting <paramref name="modulus"/> at most
    /// twice, on the workspace stream without a host synchronization.
    /// </summary>
    /// <param name="remainder">The remainder in <c>n + 1</c> words, in <c>[0, 3 * modulus)</c>; corrected in place, the
    /// top word 0 afterwards.</param>
    /// <param name="modulus">The modulus in <c>n</c> words; it does not overlap <paramref name="remainder"/>.</param>
    /// <exception cref="ArgumentException">The word counts are not <c>n + 1</c> and <c>n</c>.</exception>
    /// <remarks>
    /// A negative remainder, or one of <c>3 * modulus</c> or more, makes the next read of the workspace stream throw an
    /// <see cref="InvalidOperationException"/> that names <c>NWordBarrettCorrectionKernel</c>.
    /// </remarks>
    internal static void Correct(GpuBigUInt remainder, GpuBigUInt modulus)
    {
        if (remainder.NumWords != modulus.NumWords + 1)
        {
            throw new ArgumentException(
                $"The remainder needs one word more than the modulus. remainder: {remainder.NumWords}, " +
                $"modulus: {modulus.NumWords} words.", nameof(remainder));
        }

        var workspace = remainder.Workspace;
        GpuBigIntDivRemKernels.LaunchNWordBarrettCorrectionKernelPtr(
            remainder.ToProxy(), remainder.NumWords, modulus.ToProxy(), modulus.NumWords,
            workspace.CorrectionStatusProxy, gridDimX: 1, blockDimX: CorrectionBlockSize, hStream: workspace.Stream);
        workspace.CorrectionStatus?.MarkPending();
    }
}
