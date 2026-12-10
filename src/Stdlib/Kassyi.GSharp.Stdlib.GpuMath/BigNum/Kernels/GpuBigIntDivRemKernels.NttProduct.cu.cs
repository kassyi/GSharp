namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

using static NttPrimeArithmetic;

public static partial class GpuBigIntDivRemKernels
{
    // Dummy device function to force the generator to emit NttResidues before methods that take it as a parameter.
    [GpuDeviceFunction]
    private static void ForceEmitNttResiduesForDivRem(NttResidues residues)
    {
    }

    /// <summary>
    /// Writes the 16-bit limbs of <paramref name="source"/> (<paramref name="numWords"/> words, zero beyond) into each
    /// of the <paramref name="residueCount"/> residue columns of <paramref name="residues"/>, <paramref name="m"/>
    /// words per column. The limbs are below every NTT prime, so the same value is the residue in every column.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttUnpack16Residues(
        [GpuReadOnly] uint[] source,
        int numWords,
        uint[] residues,
        int m,
        int residueCount)
    {
        Gpu.GridStrideLoop(m, i =>
        {
            uint limb = 0u;
            int wordIdx = i >> 1;
            if (wordIdx < numWords)
            {
                uint word = source[wordIdx];
                limb = (i & 1) == 0 ? (word & 0xFFFFu) : (word >> 16);
            }

            for (int residue = 0; residue < residueCount; residue++)
            {
                residues[residue * m + i] = limb;
            }
        });
    }

    /// <summary>
    /// Unpacks <paramref name="operand"/> into 16-bit limbs and runs the forward NTT of every residue column in one
    /// pass into <paramref name="destination"/>. Ends with a grid synchronization.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttTransformOperand16(
        NewtonRaphsonContext core,
        uint[] operand,
        int numWords,
        NttResidues destination)
    {
        var m = core.Ntt.TransformLength;
        var residueCount = core.Ntt.ResidueCount;
        var nttScratch = core.Workspace.NttScratch;
        var words = Gpu.NotNull(destination.Words);

        ExecuteNttUnpack16Residues(operand, numWords, words, m, residueCount);
        Gpu.SyncGrid();

        var forward = new NumberTheoreticTransform
        {
            Buffer = words,
            TemporaryBuffer = nttScratch.TmpBuf,
            Twiddle = core.Ntt.TwiddleFactors.Forward,
            Grid = GpuBigIntNttKernels.CreateNttGridContext(m),
            ResidueCount = residueCount
        };
        GpuBigIntNttKernels.ExecuteForwardNtt(forward);
    }

    /// <summary>
    /// Multiplies <paramref name="left"/> and <paramref name="right"/> pointwise in the NTT domain into
    /// <paramref name="destination"/>, every residue column modulo its own prime, at the full length of the table of
    /// the context. <paramref name="destination"/> may alias <paramref name="left"/> or <paramref name="right"/>, and
    /// <paramref name="left"/> may equal <paramref name="right"/> for squaring. Ends with
    /// <c>CooperativeMath.SyncAllBlocks</c>.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttPointwiseResidues(
        NewtonRaphsonContext core,
        NttResidues left,
        NttResidues right,
        NttResidues destination)
    {
        ExecuteNttPointwiseResidues(core, core.Ntt.TransformLength, left, right, destination);
    }

    /// <summary>
    /// Multiplies <paramref name="left"/> and <paramref name="right"/> pointwise in the NTT domain into
    /// <paramref name="destination"/>, every residue column of <paramref name="length"/> words modulo its own prime.
    /// <paramref name="destination"/> may alias <paramref name="left"/> or <paramref name="right"/>, and
    /// <paramref name="left"/> may equal <paramref name="right"/> for squaring. Ends with
    /// <c>CooperativeMath.SyncAllBlocks</c>.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttPointwiseResidues(
        NewtonRaphsonContext core,
        int length,
        NttResidues left,
        NttResidues right,
        NttResidues destination)
    {
        var leftWords = Gpu.NotNull(left.Words);
        var rightWords = Gpu.NotNull(right.Words);
        var destinationWords = Gpu.NotNull(destination.Words);

        // The residue column of an element is its index divided by the length, a power of two.
        int log2Length = 0;
        while ((1 << log2Length) < length)
        {
            log2Length++;
        }

        Gpu.GridStrideLoop(core.Ntt.ResidueCount * length, index =>
        {
            var modulus = PrimeModulusAt(index >> log2Length);
            destinationWords[index] = ModMul(leftWords[index], rightWords[index], modulus);
        });
        CooperativeMath.SyncAllBlocks();
    }

    /// <summary>
    /// Runs the inverse NTT of every residue column of <paramref name="residues"/> in one pass, recombines the columns
    /// via 2-prime CRT, and resolves carries into <paramref name="resultDest"/>. Ends with a grid synchronization.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttResiduesToWords16(
        NewtonRaphsonContext core,
        NttResidues residues,
        uint[] resultDest,
        int numWordsResult,
        int chunkSize)
    {
        var m = core.Ntt.TransformLength;
        var nttScratch = core.Workspace.NttScratch;
        var words = Gpu.NotNull(residues.Words);

        var inverse = new NumberTheoreticTransform
        {
            Buffer = words,
            TemporaryBuffer = nttScratch.TmpBuf,
            Twiddle = core.Ntt.TwiddleFactors.Inverse,
            Grid = GpuBigIntNttKernels.CreateNttGridContext(m),
            IsInverse = true,
            ResidueCount = core.Ntt.ResidueCount
        };
        GpuBigIntNttKernels.ExecuteInverseNtt(inverse);

        GpuBigIntNttKernels.ExecuteNttCrt2Residues(words, m, core.Ntt.InverseLength1, core.Ntt.InverseLength2,
            nttScratch.UncarriedLow, nttScratch.UncarriedHigh);
        Gpu.SyncGrid();

        int numBlocks = (numWordsResult + chunkSize - 1) / chunkSize;
        GpuBigIntNttKernels.ExecuteResolveNttCarriesBlocked(nttScratch.UncarriedLow, nttScratch.UncarriedHigh,
            resultDest, nttScratch.BlockCarries, m, numWordsResult, chunkSize);
        Gpu.SyncGrid();
        GpuBigIntNttKernels.ExecuteResolveNttCarriesApply(resultDest, nttScratch.BlockCarries, numWordsResult,
            chunkSize, numBlocks);
        Gpu.SyncGrid();
    }

    /// <summary>
    /// Multiplies <paramref name="operand"/> by a pre-transformed residue slot <paramref name="kept"/> using
    /// <c>NttScratch.Product</c> as temporary storage and writes <paramref name="numWordsResult"/> words to
    /// <paramref name="resultDest"/>. Ends with a grid synchronization.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttMultiplyByKept16(
        NewtonRaphsonContext core,
        uint[] operand,
        int numWords,
        NttResidues kept,
        uint[] resultDest,
        int numWordsResult,
        int chunkSize)
    {
        var product = core.Workspace.NttScratch.Product;
        ExecuteNttTransformOperand16(core, operand, numWords, product);
        ExecuteNttPointwiseResidues(core, product, kept, product);
        ExecuteNttResiduesToWords16(core, product, resultDest, numWordsResult, chunkSize);
    }

    /// <summary>
    /// Multiplies two pre-transformed residue slots <paramref name="left"/> and <paramref name="right"/> through
    /// <c>NttScratch.Product</c> and writes <paramref name="numWordsResult"/> words to
    /// <paramref name="resultDest"/>. Ends with a grid synchronization.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteNttMultiplyKept16(
        NewtonRaphsonContext core,
        NttResidues left,
        NttResidues right,
        uint[] resultDest,
        int numWordsResult,
        int chunkSize)
    {
        var product = core.Workspace.NttScratch.Product;
        ExecuteNttPointwiseResidues(core, left, right, product);
        ExecuteNttResiduesToWords16(core, product, resultDest, numWordsResult, chunkSize);
    }

    /// <summary>
    /// Copies <paramref name="source"/> shifted right by <paramref name="shiftBits"/> bits into
    /// <paramref name="destination"/>, zero-filling reads past <paramref name="sourceWords"/>. Ends with
    /// <c>CooperativeMath.SyncAllBlocks</c>.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ShiftRightIntoResult(
        uint[] source,
        int sourceWords,
        uint[] destination,
        int destWords,
        int shiftBits)
    {
        int wordShift = shiftBits / 32;
        int bitShift = shiftBits % 32;

        Gpu.GridStrideLoop(destWords, idx =>
        {
            int srcIdx = idx + wordShift;
            uint w0 = (srcIdx < sourceWords) ? source[srcIdx] : 0u;
            uint w1 = (srcIdx + 1 < sourceWords) ? source[srcIdx + 1] : 0u;
            destination[idx] = (w0 >> bitShift) | (bitShift == 0 ? 0u : (w1 << (32 - bitShift)));
        });
        CooperativeMath.SyncAllBlocks();
    }
}
