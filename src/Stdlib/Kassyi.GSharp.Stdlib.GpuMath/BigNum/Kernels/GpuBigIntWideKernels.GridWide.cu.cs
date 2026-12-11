// ReSharper disable All
#pragma warning disable IDE0051, IDE0022

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

// The carry chain of an addition or subtraction over the whole grid, in two passes. The words are cut into tiles of
// the same width, one block each. With the carry into a tile written C(j), the carry out of tile j is
// G(j) | (P(j) & C(j)): G(j) is the carry out when 0 goes in, P(j) is set when every word of the tile passes a carry
// through. C(j) is the prefix of the summaries (G, P) of the tiles before j, which is again a carry chain.
// The first pass writes every tile as if 0 went in, and its summary. The second pass finds C(j) from the summaries
// and adds 1 to the tile when C(j) is 1; the 1 ripples through the words that are all ones, and stops in the tile.
public static partial class GpuBigIntWideKernels
{
    // The summary word of a tile: bit 0 is G, bit 1 is P, bit 2 is set when a word above the result is not zero with
    // 0 going into the tile, bit 3 when it is not zero with 1 going in
    private const uint TileGenerateBit = 1u;

    private const uint TilePropagateBit = 2u;

    private const uint TileHighBit = 4u;

    private const uint TileHighWithCarryBit = 8u;

    /// <summary>
    /// The block's shared memory of the grid-wide passes: the carry of each warp (words 0 to 31), then the flags of
    /// <see cref="TileFlagWord"/> to <see cref="TileHighWithCarryWord"/>.
    /// </summary>
    public const int TileChainWords = 35;

    // A word of the tile is not a carry-propagating word (first pass); the carry into the tile (second pass)
    public const int TileFlagWord = 32;

    // A word above the result is not zero with 0 going in (first pass); some tile has such a word (second pass)
    public const int TileHighWord = 33;

    // A word above the result is not zero with 1 going in (first pass)
    private const int TileHighWithCarryWord = 34;

    /// <summary>
    /// First pass of <see cref="AddSubWideKernel"/> over the whole grid: block <c>j</c> adds or subtracts the words
    /// <c>j * tileWords</c> up to <c>(j + 1) * tileWords</c> as if no carry came in, writes them below
    /// <paramref name="resultWords"/>, and writes its summary to <c>summary[j]</c>. <paramref name="words"/> is the
    /// word count of the sum over every word of the operands and of the result. Launch <c>ceil(words / tileWords)</c>
    /// blocks of <c>min(1024, tileWords)</c> threads, with <paramref name="tileWords"/> a multiple of 32. The result
    /// may be <paramref name="a"/> or <paramref name="b"/> itself, but must not only partly overlap them. Followed by
    /// <see cref="AddSubWideCarryKernel"/>.
    /// </summary>
    [GpuKernel]
    public static void AddSubWideTileKernel(uint[] a, int aWords, uint[] b, int bWords, uint[] result,
        int resultWords, int words, int subtract, int tileWords, uint[] summary)
    {
        SharedMemory<uint> chain = new SharedMemory<uint>(TileChainWords);
        bool modular = (subtract & ModuloMode) != 0;

        TileAddOperands operands = new TileAddOperands
        {
            A = a,
            AWords = aWords,
            B = b,
            BWords = bWords,
            ScalarB = 0u,
            ComplementB = (subtract & 1) == 1,
        };

        AddTileWords(operands, result, resultWords, words, !modular, tileWords, summary, chain);
    }

    /// <summary>
    /// Second pass of <see cref="AddSubWideKernel"/> over the whole grid: block <c>j</c> finds the carry into its tile
    /// from <paramref name="summary"/> and adds it to the tile. The last block also reports what
    /// <see cref="AddSubWideKernel"/> reports. Launch it with the shape of <see cref="AddSubWideTileKernel"/>, after
    /// it on the same stream.
    /// </summary>
    [GpuKernel]
    public static void AddSubWideCarryKernel(uint[] result, int resultWords, int words, int subtract, int tileWords,
        int tileCount, uint[] summary, uint[] status)
    {
        SharedMemory<uint> chain = new SharedMemory<uint>(TileChainWords);
        bool sub = (subtract & 1) == 1;
        bool modular = (subtract & ModuloMode) != 0;
        int tile = BlockIndex.X;
        bool reporter = !modular && tile == tileCount - 1;

        uint topCarry = ScanTileSummaries(summary, tileCount, sub, reporter, chain);
        uint carryIn = chain[TileFlagWord];

        int tileStart = tile * tileWords;
        int tileEnd = tileStart + tileWords < words ? tileStart + tileWords : words;
        int lowEnd = tileEnd < resultWords ? tileEnd : resultWords;
        if (carryIn != 0u)
        {
            IncrementTileWords(result, tileStart, lowEnd, chain);
        }

        if (reporter && ThreadIndex.X == 0)
        {
            ReportAddSubtract(status, sub, topCarry, chain[TileHighWord]);
        }
    }

    /// <summary>
    /// The operands of <see cref="AddTileWords"/>: <c>A + B</c>, or <c>A + ~B</c> with <see cref="ComplementB"/>.
    /// Word <c>i</c> of <c>B</c> is <see cref="ScalarB"/> at <c>i == 0</c> and 0 above when <see cref="BWords"/> is 0
    /// (a scalar operand); <c>A</c> and <c>B</c> read as 0 at and above their word counts.
    /// </summary>
    public struct TileAddOperands
    {
        [GpuReadOnly]
        public uint[] A;

        public int AWords;

        [GpuReadOnly]
        public uint[] B;

        public int BWords;
        public uint ScalarB;
        public bool ComplementB;
    }

    /// <summary>
    /// The first pass over one tile (the block's own <c>BlockIndex.X</c>): the carry chain of
    /// <see cref="AddWords"/> over the words of the tile, with 0 going in. With
    /// <paramref name="checkHigh"/> the summary also tells, for 0 and for 1 going in, whether a word at or above
    /// <paramref name="resultWords"/> is not zero. Every thread of the block calls it.
    /// </summary>
    [GpuDeviceFunction]
    public static void AddTileWords(TileAddOperands operands, uint[] result, int resultWords, int words,
        bool checkHigh, int tileWords, uint[] summary, SharedMemory<uint> chain)
    {
        int tid = ThreadIndex.X;
        int bDim = BlockDimension.X;
        int laneId = tid % 32;
        int warpId = tid / 32;

        int tileStart = BlockIndex.X * tileWords;
        int tileEnd = tileStart + tileWords < words ? tileStart + tileWords : words;
        bool checkTile = checkHigh && tileEnd > resultWords;

        if (tid == 0)
        {
            chain[TileFlagWord] = 0u;
            chain[TileHighWord] = 0u;
            chain[TileHighWithCarryWord] = 0u;
        }

        Gpu.SyncThreads();

        // The carry out of the words so far, with 0 and with 1 going into the tile
        uint carry = 0u;
        uint carryWithCarry = 0u;
        bool withCarryStarted = false;
        for (int offset = tileStart; offset < tileEnd; offset += bDim)
        {
            int idx = offset + tid;
            bool valid = idx < tileEnd;
            uint valA = valid && idx < operands.AWords ? operands.A[idx] : 0u;
            uint valB = valid && idx < operands.BWords ? operands.B[idx] : (idx == 0 ? operands.ScalarB : 0u);
            if (operands.ComplementB)
            {
                valB = ~valB;
            }

            ulong sum = (ulong)valA + valB;

            // A thread past the tile end is the neutral element of the chain: it generates nothing and propagates
            uint g = valid ? (uint)(sum >> 32) : 0u;
            uint p = valid ? ((uint)sum == 0xFFFFFFFFu ? 1u : 0u) : 1u;

            // Read before the scan below, which the threads that write the flag only leave after all have entered it
            uint carryBefore = carry;
            uint notAllPropagate = checkTile ? chain[TileFlagWord] : 0u;

            uint carryIn = GpuBigIntVectorKernels.PropagateBlockCarry(g, p, carry, chain, laneId, warpId, bDim,
                out carry);

            uint word = (uint)sum + carryIn;
            if (valid)
            {
                if (idx < resultWords)
                {
                    result[idx] = word;
                }
                else if (checkHigh && word != 0u)
                {
                    chain[TileHighWord] = 1u;
                }

                if (p == 0u)
                {
                    chain[TileFlagWord] = 1u;
                }
            }

            // With 1 going into the tile: the words above the result in this chunk. 1 going in is 0 going in plus
            // the carry that all the words before pass on.
            if (checkTile && offset + bDim > resultWords)
            {
                if (!withCarryStarted)
                {
                    carryWithCarry = carryBefore | (notAllPropagate == 0u ? 1u : 0u);
                    withCarryStarted = true;
                }

                Gpu.SyncThreads();
                uint carryInWithCarry = GpuBigIntVectorKernels.PropagateBlockCarry(g, p, carryWithCarry, chain,
                    laneId, warpId, bDim, out carryWithCarry);
                if (valid && idx >= resultWords && (uint)sum + carryInWithCarry != 0u)
                {
                    chain[TileHighWithCarryWord] = 1u;
                }
            }

            Gpu.SyncThreads();
        }

        if (tid == 0)
        {
            uint propagate = chain[TileFlagWord] == 0u ? TilePropagateBit : 0u;
            uint high = chain[TileHighWord] != 0u ? TileHighBit : 0u;
            uint highWithCarry = chain[TileHighWithCarryWord] != 0u ? TileHighWithCarryBit : 0u;
            summary[BlockIndex.X] = (carry & TileGenerateBit) | propagate | high | highWithCarry;
        }
    }

    /// <summary>
    /// The carry into the block's own tile (<c>BlockIndex.X</c>) from the summaries of the tiles before it, left in
    /// word <see cref="TileFlagWord"/> of <paramref name="chain"/>; with <paramref name="reportHigh"/> the scan runs
    /// over every tile, word <see cref="TileHighWord"/> is set when a word above the result is not zero once the
    /// carries are in, and the carry out of the last tile is returned. Every thread of the block calls it.
    /// </summary>
    [GpuDeviceFunction]
    public static uint ScanTileSummaries([GpuReadOnly] uint[] summary, int tileCount, bool subtract, bool reportHigh,
        SharedMemory<uint> chain)
    {
        int tid = ThreadIndex.X;
        int bDim = BlockDimension.X;
        int laneId = tid % 32;
        int warpId = tid / 32;
        int tile = BlockIndex.X;
        int limit = reportHigh ? tileCount : tile + 1;

        if (tid == 0)
        {
            chain[TileFlagWord] = 0u;
            chain[TileHighWord] = 0u;
        }

        Gpu.SyncThreads();

        // The carry into tile 0 is the +1 of a two's complement difference. The tile after the last one stands for
        // the carry out of the whole chain.
        uint blockCarryIn = subtract ? 1u : 0u;
        for (int offset = 0; offset < limit; offset += bDim)
        {
            int k = offset + tid;
            bool valid = k < limit;
            uint packed = valid ? summary[k] : 0u;
            uint g = packed & TileGenerateBit;
            uint p = valid ? (packed >> 1) & 1u : 1u;

            uint carryIn = GpuBigIntVectorKernels.PropagateBlockCarry(g, p, blockCarryIn, chain, laneId, warpId, bDim,
                out blockCarryIn);

            if (k == tile)
            {
                chain[TileFlagWord] = carryIn;
            }

            if (reportHigh && valid && ((carryIn != 0u ? packed >> 3 : packed >> 2) & 1u) != 0u)
            {
                chain[TileHighWord] = 1u;
            }

            Gpu.SyncThreads();
        }

        return blockCarryIn;
    }

    /// <summary>
    /// <c>x = x + 1</c> over the words <paramref name="start"/> up to <paramref name="end"/> of
    /// <paramref name="x"/>, in place; a carry out of the last word is dropped. The carry stops at the first word that
    /// is not all ones, and the loop stops with it. Every thread of the block calls it.
    /// </summary>
    [GpuDeviceFunction]
    public static void IncrementTileWords(uint[] x, int start, int end, SharedMemory<uint> chain)
    {
        int tid = ThreadIndex.X;
        int bDim = BlockDimension.X;
        int laneId = tid % 32;
        int warpId = tid / 32;

        uint blockCarryIn = 1u;
        for (int offset = start; offset < end && blockCarryIn != 0u; offset += bDim)
        {
            int idx = offset + tid;
            bool valid = idx < end;
            uint value = valid ? x[idx] : 0u;
            uint p = valid ? (value == 0xFFFFFFFFu ? 1u : 0u) : 1u;

            uint carryIn = GpuBigIntVectorKernels.PropagateBlockCarry(0u, p, blockCarryIn, chain, laneId, warpId,
                bDim, out blockCarryIn);
            if (valid)
            {
                x[idx] = value + carryIn;
            }

            Gpu.SyncThreads();
        }
    }
}
