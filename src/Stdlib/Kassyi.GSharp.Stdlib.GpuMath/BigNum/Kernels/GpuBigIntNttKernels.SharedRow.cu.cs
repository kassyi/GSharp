// ReSharper disable All

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

using static NttPrimeArithmetic;

// The shared-memory row transform of the cooperative NTT: rows in batches, one thread per butterfly.
public static partial class GpuBigIntNttKernels
{
    [GpuDeviceFunction]
    public static void ExecuteNttSharedRow(NumberTheoreticTransform args)
    {
        int halfLength = args.CurrentL / 2;

        int maxLog2Length = 0;
        while ((1 << maxLog2Length) < args.CurrentL)
        {
            maxLog2Length++;
        }

        // One thread per butterfly: a block of B threads holds B / (L / 2) rows at once (at least one, strided).
        int paddedLength = args.CurrentL + (args.CurrentL >> 5);
        int rowsPerBatch = BlockDimension.X >> (maxLog2Length - 1);
        if (rowsPerBatch < 1)
        {
            rowsPerBatch = 1;
        }

        var sRows = new SharedMemory<uint>(rowsPerBatch * paddedLength);

        // Which of two layouts of the rows to use is decided once per launch from values every thread shares. When the
        // rows of one column that a block takes do not fill a batch, the columns are packed into one row space so
        // that their rows share the batches and the blocks; otherwise each column fills its batches by itself and
        // the columns go one after the other. The packed layout splits a global row into column and row with a shift,
        // which is right only when MaxBlocks is a power of two (the row counts N1 and N2 of the matrix split, or 1);
        // any other row count takes the column loop.
        int residueCount = args.ResidueCount < 1 ? 1 : args.ResidueCount;
        int rowsOfBlockPerColumn = (args.MaxBlocks + GridDimension.X - 1) / GridDimension.X;
        bool rowsArePowerOfTwo = (args.MaxBlocks & (args.MaxBlocks - 1)) == 0;
        if (residueCount > 1 && rowsArePowerOfTwo && rowsOfBlockPerColumn < rowsPerBatch)
        {
            ExecuteNttSharedRowPacked(
                sRows, args, halfLength, maxLog2Length, paddedLength, rowsPerBatch, residueCount);
        }
        else
        {
            ExecuteNttSharedRowByColumn(
                sRows, args, halfLength, maxLog2Length, paddedLength, rowsPerBatch, residueCount);
        }
    }

    // The residue columns go one after the other with no grid synchronization between them: each lives in its own
    // range of the buffers, and the last SyncThreads of a batch guards the shared rows. Every thread of a block
    // takes the same residue, so the choice of the column and its modulus is uniform within the block.
    [GpuDeviceFunction]
    private static void ExecuteNttSharedRowByColumn(
        SharedMemory<uint> sRows,
        NumberTheoreticTransform args,
        int halfLength,
        int maxLog2Length,
        int paddedLength,
        int rowsPerBatch,
        int residueCount)
    {
        for (int residue = 0; residue < residueCount; residue++)
        {
            // Row 0 of each column goes to a different block, so that when a pass has fewer rows than the grid has
            // blocks, the columns use different blocks instead of queuing behind block 0.
            int firstBlock = (residue * args.MaxBlocks) % GridDimension.X;
            int virtualBlock = BlockIndex.X - firstBlock;
            if (virtualBlock < 0)
            {
                virtualBlock += GridDimension.X;
            }

            int residueBase = residue * args.Grid.M;
            var modulus = new NttPrimeModulus { P = args.P, Pm = args.Pm };
            if (residueCount > 1)
            {
                modulus = PrimeModulusAt(residue);
            }

            // The rows of this block are virtualBlock + k * GridDimension.X, k = 0 .. rowsOfBlock - 1.
            int rowsOfBlock = (args.MaxBlocks - virtualBlock + GridDimension.X - 1) / GridDimension.X;
            for (int firstSlot = 0; firstSlot < rowsOfBlock; firstSlot += rowsPerBatch)
            {
                int batchRows = rowsOfBlock - firstSlot < rowsPerBatch ? rowsOfBlock - firstSlot : rowsPerBatch;
                int firstRow = virtualBlock + firstSlot * GridDimension.X;
                ExecuteNttSharedRowBatch(
                    sRows, args, modulus, halfLength, maxLog2Length, paddedLength, firstRow, batchRows, residueBase);
            }
        }
    }

    // The rows of all the residue columns are one row space of residueCount * MaxBlocks rows, the columns back to
    // back: global row g is row g mod MaxBlocks of column g / MaxBlocks (MaxBlocks is a power of two when there are
    // several columns: a row count N1 or N2 of the matrix split, or 1). Block b takes the rows b + k * G, so a batch
    // can hold rows of different columns. The slot of a thread is the same in every phase and turn of a batch, so the
    // column, row and modulus are resolved once per batch; they differ between the threads of a warp only when a row
    // has fewer than 32 butterflies.
    [GpuDeviceFunction]
    private static void ExecuteNttSharedRowPacked(
        SharedMemory<uint> sRows,
        NumberTheoreticTransform args,
        int halfLength,
        int maxLog2Length,
        int paddedLength,
        int rowsPerBatch,
        int residueCount)
    {
        int log2Rows = 0;
        while ((1 << log2Rows) < args.MaxBlocks)
        {
            log2Rows++;
        }

        // The rows of this block are BlockIndex.X + k * GridDimension.X, k = 0 .. rowsOfBlock - 1.
        int rowsOfBlock = (residueCount * args.MaxBlocks - BlockIndex.X + GridDimension.X - 1) / GridDimension.X;
        for (int firstSlot = 0; firstSlot < rowsOfBlock; firstSlot += rowsPerBatch)
        {
            int batchRows = rowsOfBlock - firstSlot < rowsPerBatch ? rowsOfBlock - firstSlot : rowsPerBatch;
            int firstRow = BlockIndex.X + firstSlot * GridDimension.X;
            ExecuteNttSharedRowPackedBatch(
                sRows, args, halfLength, maxLog2Length, paddedLength, firstRow, batchRows, log2Rows);
        }
    }

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ExecuteNttSharedRowPackedBatch(
        SharedMemory<uint> sRows,
        NumberTheoreticTransform args,
        int halfLength,
        int maxLog2Length,
        int paddedLength,
        int firstRow,
        int batchRows,
        int log2Rows)
    {
        // A batch has at most B threads' worth of butterflies when a row has at most B of them (one turn, slot =
        // thread / (L / 2)), and one slot when a row has more (slot 0): the slot of this thread is fixed.
        int batchThreads = batchRows * halfLength;
        int slot = ThreadIndex.X >> (maxLog2Length - 1);
        int globalRow = firstRow + slot * GridDimension.X;
        int residue = globalRow >> log2Rows;
        int rowIndex = globalRow - (residue << log2Rows);
        int residueBase = residue * args.Grid.M;
        var modulus = PrimeModulusAt(residue);

        for (int id = ThreadIndex.X; id < batchThreads; id += BlockDimension.X)
        {
            ExecuteNttLoadAndTwiddleBefore(sRows, slot * paddedLength, args,
                rowIndex, id & (halfLength - 1), maxLog2Length, modulus, residueBase);
        }

        Gpu.SyncThreads();

        for (int step = 0; step < maxLog2Length; step++)
        {
            for (int id = ThreadIndex.X; id < batchThreads; id += BlockDimension.X)
            {
                ExecuteNttButterflyStep(
                    sRows, slot * paddedLength, args, step, id & (halfLength - 1), modulus, residueBase);
            }

            Gpu.SyncThreads();
        }

        for (int id = ThreadIndex.X; id < batchThreads; id += BlockDimension.X)
        {
            ExecuteNttTwiddleAfterAndStore(sRows, slot * paddedLength, args,
                rowIndex, id & (halfLength - 1), modulus, residueBase);
        }

        Gpu.SyncThreads();
    }

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ExecuteNttSharedRowBatch(
        SharedMemory<uint> sRows,
        NumberTheoreticTransform args,
        NttPrimeModulus modulus,
        int halfLength,
        int maxLog2Length,
        int paddedLength,
        int firstRow,
        int batchRows,
        int residueBase)
    {
        int batchThreads = batchRows * halfLength;
        for (int id = ThreadIndex.X; id < batchThreads; id += BlockDimension.X)
        {
            int slot = id >> (maxLog2Length - 1);
            ExecuteNttLoadAndTwiddleBefore(sRows, slot * paddedLength, args,
                firstRow + slot * GridDimension.X, id & (halfLength - 1), maxLog2Length, modulus, residueBase);
        }

        Gpu.SyncThreads();

        for (int step = 0; step < maxLog2Length; step++)
        {
            for (int id = ThreadIndex.X; id < batchThreads; id += BlockDimension.X)
            {
                int slot = id >> (maxLog2Length - 1);
                ExecuteNttButterflyStep(
                    sRows, slot * paddedLength, args, step, id & (halfLength - 1), modulus, residueBase);
            }

            Gpu.SyncThreads();
        }

        for (int id = ThreadIndex.X; id < batchThreads; id += BlockDimension.X)
        {
            int slot = id >> (maxLog2Length - 1);
            ExecuteNttTwiddleAfterAndStore(sRows, slot * paddedLength, args,
                firstRow + slot * GridDimension.X, id & (halfLength - 1), modulus, residueBase);
        }

        Gpu.SyncThreads();
    }

    [GpuDeviceFunction]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ElementIndex(NumberTheoreticTransform args, int rowIndex, int element, int residueBase) =>
        args.ColumnStride == 0
            ? residueBase + rowIndex * args.CurrentL + element
            : residueBase + rowIndex + element * args.ColumnStride;

    [GpuDeviceFunction]
    private static void ExecuteNttLoadAndTwiddleBefore(
        SharedMemory<uint> sRows, int rowBase, NumberTheoreticTransform args,
        int rowIndex, int threadId, int maxLog2Length, NttPrimeModulus modulus, int residueBase)
    {
        int currentLength = args.CurrentL;
        uint value1 = args.Buffer[ElementIndex(args, rowIndex, threadId, residueBase)];
        uint value2 = args.Buffer[ElementIndex(args, rowIndex, threadId + currentLength / 2, residueBase)];

        uint reversedThreadId1 = Gpu.BitReverse((uint)threadId) >> (32 - maxLog2Length);
        uint reversedThreadId2 = Gpu.BitReverse((uint)(threadId + currentLength / 2)) >> (32 - maxLog2Length);

        if (args.ApplyTwiddleBefore)
        {
            ulong transformMask = (ulong)(args.Grid.M - 1);
            ulong twiddleIndex1 = ((ulong)rowIndex * (ulong)threadId) & transformMask;
            value1 = ModMul(value1, args.Twiddle[(twiddleIndex1 + (ulong)residueBase) << args.TwiddleShift], modulus);

            ulong twiddleIndex2 = ((ulong)rowIndex * (ulong)(threadId + (currentLength >> 1))) & transformMask;
            value2 = ModMul(value2, args.Twiddle[(twiddleIndex2 + (ulong)residueBase) << args.TwiddleShift], modulus);
        }

        sRows[rowBase + (int)(reversedThreadId1 + (reversedThreadId1 >> 5))] = value1;
        sRows[rowBase + (int)(reversedThreadId2 + (reversedThreadId2 >> 5))] = value2;
    }

    [GpuDeviceFunction]
    private static void ExecuteNttButterflyStep(
        SharedMemory<uint> sRows, int rowBase, NumberTheoreticTransform args,
        int step, int threadId, NttPrimeModulus modulus, int residueBase)
    {
        int halfLength = 1 << step;
        int blockIndex = threadId >> step;
        int elementIndex = threadId & (halfLength - 1);
        int position = (blockIndex << (step + 1)) + elementIndex;

        int twiddleFactorIndex = elementIndex * (args.Grid.M >> (step + 1));
        uint twiddleFactor = args.Twiddle[(residueBase + twiddleFactorIndex) << args.TwiddleShift];

        int padPos = rowBase + position + (position >> 5);
        int posHalf = position + halfLength;
        int padPosHalf = rowBase + posHalf + (posHalf >> 5);

        uint leftTerm = sRows[padPos];
        uint rightTerm = ModMul(sRows[padPosHalf], twiddleFactor, modulus);

        sRows[padPos] = ModAdd(leftTerm, rightTerm, modulus.P);
        sRows[padPosHalf] = ModSub(leftTerm, rightTerm, modulus.P);
    }

    [GpuDeviceFunction]
    private static void ExecuteNttTwiddleAfterAndStore(
        SharedMemory<uint> sRows, int rowBase, NumberTheoreticTransform args,
        int rowIndex, int threadId, NttPrimeModulus modulus, int residueBase)
    {
        int currentLength = args.CurrentL;
        int halfL = currentLength / 2;

        int padId1 = rowBase + threadId + (threadId >> 5);
        int idx2 = threadId + halfL;
        int padId2 = rowBase + idx2 + (idx2 >> 5);

        uint output1 = sRows[padId1];
        uint output2 = sRows[padId2];

        if (args.ApplyTwiddleAfter)
        {
            ulong transformMask = (ulong)(args.Grid.M - 1);
            ulong twiddleIndex1 = ((ulong)rowIndex * (ulong)threadId) & transformMask;
            output1 = ModMul(output1, args.Twiddle[(twiddleIndex1 + (ulong)residueBase) << args.TwiddleShift], modulus);

            ulong twiddleIndex2 = ((ulong)rowIndex * (ulong)(threadId + (currentLength >> 1))) & transformMask;
            output2 = ModMul(output2, args.Twiddle[(twiddleIndex2 + (ulong)residueBase) << args.TwiddleShift], modulus);
        }

        args.TemporaryBuffer[ElementIndex(args, rowIndex, threadId, residueBase)] = output1;
        args.TemporaryBuffer[ElementIndex(args, rowIndex, idx2, residueBase)] = output2;
    }
}
