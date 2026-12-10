// ReSharper disable All

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

using static NttPrimeArithmetic;

// The three-prime tail of the cooperative NTT of 32-bit digits: the Garner recombination of the three residue columns
// into 96-bit coefficients and the carry resolution of three-word coefficients, with the per-chunk step that the
// two-prime resolution shares. The rest of the two-prime code is in GpuBigIntNttKernels.cu.cs, the row transform in
// GpuBigIntNttKernels.SharedRow.cu.cs.
public static partial class GpuBigIntNttKernels
{
    /// <summary>
    /// Recombines the three residue columns of an inverse transform (column 0 modulo <see cref="Prime1"/>, column 1
    /// modulo <see cref="Prime2"/>, column 2 modulo <see cref="Prime3"/>, <paramref name="transformLength"/> words
    /// each, back to back) into the 96-bit coefficients <paramref name="low"/>, <paramref name="middle"/> and
    /// <paramref name="high"/> (bits 0 to 31, 32 to 63 and 64 to 95).
    /// </summary>
    /// <remarks>
    /// The scales <paramref name="inverseLength1"/>, <paramref name="inverseLength2"/> and
    /// <paramref name="inverseLength3"/> are <c>1 / transformLength</c> modulo each prime, computed once on the host.
    /// The coefficients are exact because a product of at most 2^24 words of 32-bit digits has coefficients below
    /// <c>P1 * P2 * P3</c> (see <see cref="NttPrimeArithmetic.ReconstructCrt3"/>).
    /// </remarks>
    [GpuDeviceFunction]
    internal static void ExecuteNttCrt3Residues(
        [GpuReadOnly] uint[] residues,
        int transformLength,
        uint inverseLength1,
        uint inverseLength2,
        uint inverseLength3,
        uint[] low,
        uint[] middle,
        uint[] high)
    {
        Gpu.GridStrideLoop(transformLength, index =>
        {
            uint value1 = ModMul1(residues[index], inverseLength1);
            uint value2 = ModMul2(residues[transformLength + index], inverseLength2);
            uint value3 = ModMul3(residues[2 * transformLength + index], inverseLength3);

            ReconstructCrt3(value1, value2, value3, out uint lowWord, out uint middleWord, out uint highWord);
            low[index] = lowWord;
            middle[index] = middleWord;
            high[index] = highWord;
        });
    }

    /// <summary>
    /// The sum of the coefficient parts that land in output word <paramref name="i"/> of a three-prime product of
    /// 32-bit digits: the low word of coefficient <c>i</c>, the middle word of coefficient <c>i - 1</c> and the high
    /// word of coefficient <c>i - 2</c>. Below <c>2^34</c>, since the low and middle words are below <c>2^32</c> and
    /// the high word is below <c>2^24</c> (a coefficient of a product of at most <c>2^24</c> words is below
    /// <c>2^88</c>; below <c>2^31</c> for any value the three primes can hold).
    /// </summary>
    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ComputeNttLocalSum3Word(uint[] low, uint[] middle, uint[] high, int i, int maxWordCount,
        int transformLength)
    {
        ulong localSum = 0;
        if (i < maxWordCount)
        {
            if (i < transformLength)
            {
                localSum += low[i];
            }

            if (i >= 1 && i - 1 < transformLength)
            {
                localSum += middle[i - 1];
            }

            if (i >= 2 && i - 2 < transformLength)
            {
                localSum += high[i - 2];
            }
        }

        return localSum;
    }

    /// <summary>
    /// Resolves the carries of a three-prime product of 32-bit digits: the coefficient <c>c_j</c> of weight
    /// <c>2^(32 * j)</c> is the 96-bit value <c>high[j] * 2^64 + middle[j] * 2^32 + low[j]</c>, so output word
    /// <c>i</c> gets <c>low[i] + middle[i - 1] + high[i - 2]</c> plus the carries, in chunks of one block as
    /// <see cref="ExecuteResolveNttCarriesBlocked"/>. Apply the block carries with
    /// <see cref="ExecuteResolveNttCarriesApply"/> after a barrier over all the blocks.
    /// </summary>
    [GpuDeviceFunction]
    internal static void ExecuteResolveNttCarries3Word(uint[] low, uint[] middle, uint[] high, uint[] outputBuffer,
        uint[] blockCarries, int transformLength, int maxWordCount, int chunkSize)
    {
        var numBlocks = (maxWordCount + chunkSize - 1) / chunkSize;

        for (int bIdx = BlockIndex.X; bIdx < numBlocks; bIdx += GridDimension.X)
        {
            int i = bIdx * chunkSize + ThreadIndex.X;
            ulong localSum = ComputeNttLocalSum3Word(low, middle, high, i, maxWordCount, transformLength);
            ResolveChunkCarries(localSum, outputBuffer, blockCarries, bIdx, i, maxWordCount);
        }
    }

    /// <summary>
    /// Resolves the carries of the chunk <paramref name="bIdx"/>, one word per thread: adds the carry from the word
    /// below into the word sum of every thread (<paramref name="localSum"/>, below <c>2^34</c>), stores the output
    /// word, and stores the carry out of the chunk. Ends with a block barrier.
    /// </summary>
    /// <remarks>
    /// Shared by the two-prime and the three-prime carry resolution, so that the block-scan buffers are one static
    /// shared memory allocation however many of them a kernel reaches.
    /// </remarks>
    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ResolveChunkCarries(ulong localSum, uint[] outputBuffer, uint[] blockCarries, int bIdx,
        int i, int maxWordCount)
    {
        var tIdx = ThreadIndex.X;
        var bDim = BlockDimension.X;

        var sharedCarry = new SharedMemory<uint>(32);
        var sharedH = new SharedMemory<uint>(32);

        uint L = (uint)(localSum & 0xFFFFFFFFul);
        uint H = (uint)(localSum >> 32);

        int laneId = tIdx % 32;
        int warpId = tIdx / 32;

        uint prevH = ResolveOverlapH(H, sharedH, laneId, warpId);

        ulong sum = (ulong)L + prevH;
        uint g = (uint)(sum >> 32);
        uint p = (uint)sum == 0xFFFFFFFFu ? 1u : 0u;

        uint carryIn = ComputeBlockCarryScan(g, p, sharedCarry, laneId, warpId, bDim);

        if (i < maxWordCount)
        {
            outputBuffer[i] = (uint)sum + carryIn;
        }

        if (tIdx == 0)
        {
            uint lastH = sharedH[((bDim + 31) / 32) - 1];
            uint waveCarry =
                GpuBigIntKernels.ApplyCarry(GpuBigIntKernels.UnpackCarryState(sharedCarry[((bDim + 31) / 32) - 1]),
                    0u);
            blockCarries[bIdx] = lastH + waveCarry;
        }

        Gpu.SyncThreads();
    }
}
