namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

using static NttPrimeArithmetic;

// The three-prime products of 32-bit digits of the inverse square root and reciprocal mega-kernels. The products of
// 16-bit digits over two primes (modular exponentiation) are in GpuBigIntDivRemKernels.NttProduct.cu.cs; the
// pointwise product and the shift are shared, and read the number of residue columns from the context.
public static partial class GpuBigIntDivRemKernels
{
    /// <summary>
    /// Writes the 32-bit words of <paramref name="source"/> from <paramref name="firstWord"/> on
    /// (<paramref name="numWords"/> words, zero beyond) into the three residue columns of
    /// <paramref name="residues"/>, <paramref name="m"/> words per column, each reduced modulo the prime of its column.
    /// </summary>
    /// <remarks>
    /// A 32-bit word can be at or above a prime (all three are below 2^32), so every column reduces it with
    /// <see cref="NttPrimeArithmetic.ReduceWord"/>. The consumers of these words are the butterflies of the forward
    /// transform: the right operand goes through <c>ModMul</c> (correct for any product below 2^64, so for a word
    /// below 2^32), but the left operand of <c>ModAdd</c> and <c>ModSub</c> is the word itself, and those two are
    /// specified for operands below the prime. Both would still give a value congruent to the right one and below
    /// 2^32 for an unreduced left operand (the result of <c>ModAdd</c> is <c>a + b - p</c> when <c>a &gt;= p - b</c>,
    /// of <c>ModSub</c> is <c>a - b</c> when <c>a &gt;= b</c>), and the pointwise <c>ModMul</c> brings every value
    /// below the prime again, so no test can tell the reduction from its absence; it is kept so that the operands of
    /// <c>ModAdd</c> and <c>ModSub</c> stay inside their specification.
    /// </remarks>
    [GpuDeviceFunction]
    internal static void ExecuteNttUnpack32Residues(
        [GpuReadOnly] uint[] source,
        int firstWord,
        int numWords,
        uint[] residues,
        int m)
    {
        Gpu.GridStrideLoop(m, i =>
        {
            uint word = i < numWords ? source[firstWord + i] : 0u;
            residues[i] = ReduceWord(word, Prime1);
            residues[m + i] = ReduceWord(word, Prime2);
            residues[2 * m + i] = ReduceWord(word, Prime3);
        });
    }

    /// <summary>
    /// Unpacks <paramref name="operand"/> into 32-bit digits and runs the forward NTT of the three residue columns in
    /// one pass into <paramref name="destination"/>, at the full length of the table of the context. Ends with a grid
    /// synchronization.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttTransformOperand32(
        NewtonRaphsonContext core,
        uint[] operand,
        int numWords,
        NttResidues destination)
    {
        var level = GpuBigIntNttKernels.CreateFullLengthLevel(core.Ntt);
        ExecuteNttTransformOperand32(core, level, operand, 0, numWords, destination);
    }

    /// <summary>
    /// Unpacks <paramref name="numWords"/> words of <paramref name="operand"/> from <paramref name="firstWord"/> on
    /// into 32-bit digits and runs the forward NTT of the three residue columns in one pass into
    /// <paramref name="destination"/>, at the length <paramref name="level"/>. Ends with
    /// <c>CooperativeMath.SyncAllBlocks</c>.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttTransformOperand32(
        NewtonRaphsonContext core,
        NttLevelLength level,
        uint[] operand,
        int firstWord,
        int numWords,
        NttResidues destination)
    {
        var m = level.Length;
        var nttScratch = core.Workspace.NttScratch;
        var words = Gpu.NotNull(destination.Words);

        ExecuteNttUnpack32Residues(operand, firstWord, numWords, words, m);
        CooperativeMath.SyncAllBlocks();

        var forward = new NumberTheoreticTransform
        {
            Buffer = words,
            TemporaryBuffer = nttScratch.TmpBuf,
            Twiddle = core.Ntt.TwiddleFactors.Forward,
            Grid = GpuBigIntNttKernels.CreateNttGridContext(m),
            ResidueCount = core.Ntt.ResidueCount,
            TwiddleShift = level.TwiddleShift
        };
        GpuBigIntNttKernels.ExecuteForwardNtt(forward);
    }

    /// <summary>
    /// Runs the inverse NTT of the three residue columns of <paramref name="residues"/> in one pass, recombines the
    /// columns via three-prime CRT, and resolves carries into <paramref name="resultDest"/>, at the full length of the
    /// table of the context. Ends with <c>CooperativeMath.SyncAllBlocks</c>.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttResiduesToWords32(
        NewtonRaphsonContext core,
        NttResidues residues,
        uint[] resultDest,
        int numWordsResult,
        int chunkSize)
    {
        var level = GpuBigIntNttKernels.CreateFullLengthLevel(core.Ntt);
        ExecuteNttResiduesToWords32(core, level, residues, resultDest, numWordsResult, chunkSize);
    }

    /// <summary>
    /// Runs the inverse NTT of the three residue columns of <paramref name="residues"/> in one pass, recombines the
    /// columns via three-prime CRT, and resolves carries into <paramref name="resultDest"/>, at the length
    /// <paramref name="level"/>. Ends with <c>CooperativeMath.SyncAllBlocks</c>.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttResiduesToWords32(
        NewtonRaphsonContext core,
        NttLevelLength level,
        NttResidues residues,
        uint[] resultDest,
        int numWordsResult,
        int chunkSize)
    {
        var m = level.Length;
        var nttScratch = core.Workspace.NttScratch;
        var words = Gpu.NotNull(residues.Words);
        var uncarriedMid = Gpu.NotNull(nttScratch.UncarriedMid);

        var inverse = new NumberTheoreticTransform
        {
            Buffer = words,
            TemporaryBuffer = nttScratch.TmpBuf,
            Twiddle = core.Ntt.TwiddleFactors.Inverse,
            Grid = GpuBigIntNttKernels.CreateNttGridContext(m),
            IsInverse = true,
            ResidueCount = core.Ntt.ResidueCount,
            TwiddleShift = level.TwiddleShift
        };
        GpuBigIntNttKernels.ExecuteInverseNtt(inverse);

        GpuBigIntNttKernels.ExecuteNttCrt3Residues(words, m, level.InverseLength1, level.InverseLength2,
            level.InverseLength3, nttScratch.UncarriedLow, uncarriedMid, nttScratch.UncarriedHigh);
        CooperativeMath.SyncAllBlocks();

        int numBlocks = (numWordsResult + chunkSize - 1) / chunkSize;
        GpuBigIntNttKernels.ExecuteResolveNttCarries3Word(nttScratch.UncarriedLow, uncarriedMid,
            nttScratch.UncarriedHigh, resultDest, nttScratch.BlockCarries, m, numWordsResult, chunkSize);
        CooperativeMath.SyncAllBlocks();
        GpuBigIntNttKernels.ExecuteResolveNttCarriesApply(resultDest, nttScratch.BlockCarries, numWordsResult,
            chunkSize, numBlocks);
        CooperativeMath.SyncAllBlocks();
    }

    /// <summary>
    /// Multiplies <paramref name="operand"/> by a pre-transformed residue slot <paramref name="kept"/> using
    /// <c>NttScratch.Product</c> as temporary storage and writes <paramref name="numWordsResult"/> words to
    /// <paramref name="resultDest"/>, over three primes of 32-bit digits. Ends with
    /// <c>CooperativeMath.SyncAllBlocks</c>.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttMultiplyByKept32(
        NewtonRaphsonContext core,
        uint[] operand,
        int numWords,
        NttResidues kept,
        uint[] resultDest,
        int numWordsResult,
        int chunkSize)
    {
        var product = core.Workspace.NttScratch.Product;
        ExecuteNttTransformOperand32(core, operand, numWords, product);
        ExecuteNttPointwiseResidues(core, product, kept, product);
        ExecuteNttResiduesToWords32(core, product, resultDest, numWordsResult, chunkSize);
    }

    /// <summary>
    /// Multiplies two pre-transformed residue slots <paramref name="left"/> and <paramref name="right"/> through
    /// <c>NttScratch.Product</c> and writes <paramref name="numWordsResult"/> words to
    /// <paramref name="resultDest"/>, over three primes of 32-bit digits. Ends with
    /// <c>CooperativeMath.SyncAllBlocks</c>.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttMultiplyKept32(
        NewtonRaphsonContext core,
        NttResidues left,
        NttResidues right,
        uint[] resultDest,
        int numWordsResult,
        int chunkSize)
    {
        var product = core.Workspace.NttScratch.Product;
        ExecuteNttPointwiseResidues(core, left, right, product);
        ExecuteNttResiduesToWords32(core, product, resultDest, numWordsResult, chunkSize);
    }
}
