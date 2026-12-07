namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

// The launches of the tableless row, transpose and fused middle passes. A row or fused middle launch works on the three
// primes at once: the grid has three rows and the blocks of row Y transform the buffer of prime Y + 1. A transpose is
// one launch per prime.
internal static partial class Ntt35ConvolutionLauncher
{
    // The grid rows of a launch: one per prime.
    private const uint PrimeRows = 3;

    private static void LaunchTablelessNttHost(
        GpuWorkspace workspace,
        GpuBigUInt[] buffers,
        GpuBigUInt[] tempBuffers,
        NttLaunchShape shape,
        bool isInverse)
    {
        var (m, n1, n2) = (shape.TransformLength, shape.N1, shape.N2);
        if (m <= 512)
        {
            var blockDim = (uint)Math.Max(32, m / 2);
            var padLen = m + (m >> 5);
            Ntt35TablelessKernels.LaunchMultiplyNttTablelessSharedRowResiduesKernelPtr(
                BuildRowResidues(buffers, buffers, m, m, maxBlocks: 1, isInverse, applyTwiddleAfter: false),
                gridDimX: 1, gridDimY: PrimeRows, blockDimX: blockDim,
                sharedMemBytes: (uint)((padLen + m) * 4),
                hStream: workspace.Stream);
            return;
        }

        var firstMaxBlocks = isInverse ? n1 : n2;
        var firstL = isInverse ? n2 : n1;
        var secondMaxBlocks = isInverse ? n2 : n1;
        var secondL = isInverse ? n1 : n2;

        LaunchTablelessSharedRow(workspace, buffers, buffers, m, firstMaxBlocks, firstL,
            isInverse, applyTwiddleAfter: true);
        LaunchTransposeResidues(workspace, buffers, tempBuffers, width: firstL, height: firstMaxBlocks);
        LaunchTablelessSharedRow(workspace, tempBuffers, buffers, m, secondMaxBlocks, secondL,
            isInverse, applyTwiddleAfter: false);
    }

    private static void LaunchTablelessSharedRow(
        GpuWorkspace workspace,
        GpuBigUInt[] input,
        GpuBigUInt[] output,
        int transformLength,
        int maxBlocks,
        int currentL,
        bool isInverse,
        bool applyTwiddleAfter)
    {
        var threadsNeeded = currentL / 2;
        var blockDim = (uint)Math.Min(512, Math.Max(256, threadsNeeded));
        var persistentBlocks = PersistentBlocksFor(workspace, currentL <= 2048 ? 6u : 3u);
        var gridDim = Math.Min(persistentBlocks, (uint)maxBlocks);
        var padLen = currentL + (currentL >> 5);

        Ntt35TablelessKernels.LaunchMultiplyNttTablelessSharedRowResiduesKernelPtr(
            BuildRowResidues(input, output, transformLength, currentL, maxBlocks, isInverse, applyTwiddleAfter),
            gridDimX: gridDim, gridDimY: PrimeRows, blockDimX: blockDim,
            sharedMemBytes: (uint)((padLen + currentL) * 4),
            hStream: workspace.Stream);
    }

    private static void LaunchFusedSquareNttHost(
        GpuWorkspace workspace,
        GpuBigUInt[] buffers,
        GpuBigUInt[] tempBuffers,
        NttLaunchShape shape) =>
        LaunchFusedNtt(workspace, buffers, tempBuffers, rightTransformed: null, shape);

    // Forward NTT of the buffers, pointwise product with rightTransformed and inverse NTT. The right factor's
    // transform must be complete and in natural order, as LaunchTablelessNttHost leaves it.
    private static void LaunchFusedMultiplyNttHost(
        GpuWorkspace workspace,
        GpuBigUInt[] buffers,
        GpuBigUInt[] rightTransformed,
        GpuBigUInt[] tempBuffers,
        NttLaunchShape shape) =>
        LaunchFusedNtt(workspace, buffers, tempBuffers, rightTransformed, shape);

    // A null rightTransformed squares the buffers. In a transform of more than 512 points the product happens in the
    // middle pass: the right factor's rows are laid out like the rows the middle pass transforms.
    private static void LaunchFusedNtt(
        GpuWorkspace workspace,
        GpuBigUInt[] buffers,
        GpuBigUInt[] tempBuffers,
        GpuBigUInt[]? rightTransformed,
        NttLaunchShape shape)
    {
        var (m, n1, n2) = (shape.TransformLength, shape.N1, shape.N2);
        if (m <= 512)
        {
            var blockDim = (uint)Math.Max(32, m / 2);
            var padLen = m + (m >> 5);
            LaunchFusedMiddle(
                workspace, buffers, buffers, rightTransformed, m, m, maxBlocks: 1, applyTwiddleAfter: false,
                gridDimX: 1, blockDim, sharedMemBytes: (uint)((padLen + m) * 4));
            return;
        }

        // Forward Pass 1: n2 rows of length n1 on buffer, with twiddle after.
        LaunchTablelessSharedRow(workspace, buffers, buffers, m, maxBlocks: n2, currentL: n1,
            isInverse: false, applyTwiddleAfter: true);

        // Forward Transpose: (n2 x n1) buffer -> (n1 x n2) tempBuffer.
        LaunchTransposeResidues(workspace, buffers, tempBuffers, width: n1, height: n2);

        // Fused Middle Pass: Forward Pass 2 + Pointwise Product + In-Shared Bit-Reverse + Inverse Pass 1 (with twiddle after).
        var threadsNeeded = n2 / 2;
        var midBlockDim = (uint)Math.Min(512, Math.Max(256, threadsNeeded));
        var persistentMidBlocks = PersistentBlocksFor(workspace, n2 <= 2048 ? 6u : 3u);
        var midGridDim = Math.Min(persistentMidBlocks, (uint)n1);
        var midPadLen = n2 + (n2 >> 5);
        LaunchFusedMiddle(
            workspace, tempBuffers, buffers, rightTransformed, m, n2, maxBlocks: n1, applyTwiddleAfter: true,
            midGridDim, midBlockDim, sharedMemBytes: (uint)((midPadLen + n2) * 4));

        // Inverse Transpose: (n1 x n2) buffer -> (n2 x n1) tempBuffer.
        LaunchTransposeResidues(workspace, buffers, tempBuffers, width: n2, height: n1);

        // Inverse Pass 2: n2 rows of length n1 from tempBuffer into transposed buffer.
        LaunchTablelessSharedRow(workspace, tempBuffers, buffers, m, maxBlocks: n2, currentL: n1,
            isInverse: true, applyTwiddleAfter: false);
    }

    private static void LaunchFusedMiddle(
        GpuWorkspace workspace,
        GpuBigUInt[] input,
        GpuBigUInt[] output,
        GpuBigUInt[]? rightTransformed,
        int transformLength,
        int currentL,
        int maxBlocks,
        bool applyTwiddleAfter,
        uint gridDimX,
        uint blockDim,
        uint sharedMemBytes)
    {
        if (rightTransformed is null)
        {
            Ntt35TablelessKernels.LaunchMultiplyNttFusedMiddleSquareRowResiduesKernelPtr(
                BuildFusedMiddleSquareResidues(
                    input, output, transformLength, currentL, maxBlocks, applyTwiddleAfter),
                gridDimX: gridDimX, gridDimY: PrimeRows, blockDimX: blockDim,
                sharedMemBytes: sharedMemBytes, hStream: workspace.Stream);
            return;
        }

        Ntt35TablelessKernels.LaunchMultiplyNttFusedMiddleMultiplyRowResiduesKernelPtr(
            BuildFusedMiddleMultiplyResidues(
                input, output, rightTransformed, transformLength, currentL, maxBlocks, applyTwiddleAfter),
            gridDimX: gridDimX, gridDimY: PrimeRows, blockDimX: blockDim,
            sharedMemBytes: sharedMemBytes, hStream: workspace.Stream);
    }

    // One launch per prime: the three 32 x 32 tile transposes of a batched launch took far longer than three launches
    // of one matrix each.
    private static void LaunchTransposeResidues(
        GpuWorkspace workspace,
        GpuBigUInt[] input,
        GpuBigUInt[] output,
        int width,
        int height)
    {
        for (var i = 0; i < input.Length; i++)
        {
            KernelAdvancedMathHandler.LaunchTranspose(
                workspace, input[i].ToProxy(), output[i].ToProxy(), width, height);
        }
    }

    // The first pass of a transform multiplies by powers of the root of the whole transform after its rows
    // (applyTwiddleAfter), every other pass by none.
    private static Ntt35TablelessKernels.AotContexts.NttTablelessRowResidues BuildRowResidues(
        GpuBigUInt[] input,
        GpuBigUInt[] output,
        int transformLength,
        int currentL,
        int maxBlocks,
        bool isInverse,
        bool applyTwiddleAfter)
    {
        var primes = PrimeModulusSpec.All;
        return new Ntt35TablelessKernels.AotContexts.NttTablelessRowResidues
        {
            InputBuffer1 = input[0].ToProxy(),
            InputBuffer2 = input[1].ToProxy(),
            InputBuffer3 = input[2].ToProxy(),
            OutputBuffer1 = output[0].ToProxy(),
            OutputBuffer2 = output[1].ToProxy(),
            OutputBuffer3 = output[2].ToProxy(),
            RowRoot1 = primes[0].RootForLength(currentL, isInverse),
            RowRoot2 = primes[1].RootForLength(currentL, isInverse),
            RowRoot3 = primes[2].RootForLength(currentL, isInverse),
            RootM1 = applyTwiddleAfter ? primes[0].RootForLength(transformLength, isInverse) : 1u,
            RootM2 = applyTwiddleAfter ? primes[1].RootForLength(transformLength, isInverse) : 1u,
            RootM3 = applyTwiddleAfter ? primes[2].RootForLength(transformLength, isInverse) : 1u,
            ApplyTwiddleAfter = applyTwiddleAfter,
            MaxBlocks = maxBlocks,
            CurrentL = currentL
        };
    }

    // The fused middle pass transforms forward and then inverse: its row root is the forward root of the row length
    // and the twiddle after its inverse half uses the inverse root of the whole transform.
    private static Ntt35TablelessKernels.AotContexts.NttFusedMiddleSquareResidues BuildFusedMiddleSquareResidues(
        GpuBigUInt[] input,
        GpuBigUInt[] output,
        int transformLength,
        int currentL,
        int maxBlocks,
        bool applyTwiddleAfter)
    {
        var primes = PrimeModulusSpec.All;
        return new Ntt35TablelessKernels.AotContexts.NttFusedMiddleSquareResidues
        {
            InputBuffer1 = input[0].ToProxy(),
            InputBuffer2 = input[1].ToProxy(),
            InputBuffer3 = input[2].ToProxy(),
            OutputBuffer1 = output[0].ToProxy(),
            OutputBuffer2 = output[1].ToProxy(),
            OutputBuffer3 = output[2].ToProxy(),
            RowForwardRoot1 = primes[0].RootForLength(currentL, isInverse: false),
            RowForwardRoot2 = primes[1].RootForLength(currentL, isInverse: false),
            RowForwardRoot3 = primes[2].RootForLength(currentL, isInverse: false),
            InverseRootM1 = applyTwiddleAfter ? primes[0].RootForLength(transformLength, isInverse: true) : 1u,
            InverseRootM2 = applyTwiddleAfter ? primes[1].RootForLength(transformLength, isInverse: true) : 1u,
            InverseRootM3 = applyTwiddleAfter ? primes[2].RootForLength(transformLength, isInverse: true) : 1u,
            ApplyTwiddleAfter = applyTwiddleAfter,
            MaxBlocks = maxBlocks,
            CurrentL = currentL
        };
    }

    private static Ntt35TablelessKernels.AotContexts.NttFusedMiddleMultiplyResidues BuildFusedMiddleMultiplyResidues(
        GpuBigUInt[] input,
        GpuBigUInt[] output,
        GpuBigUInt[] rightTransformed,
        int transformLength,
        int currentL,
        int maxBlocks,
        bool applyTwiddleAfter)
    {
        var primes = PrimeModulusSpec.All;
        return new Ntt35TablelessKernels.AotContexts.NttFusedMiddleMultiplyResidues
        {
            InputBuffer1 = input[0].ToProxy(),
            InputBuffer2 = input[1].ToProxy(),
            InputBuffer3 = input[2].ToProxy(),
            OutputBuffer1 = output[0].ToProxy(),
            OutputBuffer2 = output[1].ToProxy(),
            OutputBuffer3 = output[2].ToProxy(),
            RightTransformed1 = rightTransformed[0].ToProxy(),
            RightTransformed2 = rightTransformed[1].ToProxy(),
            RightTransformed3 = rightTransformed[2].ToProxy(),
            RowForwardRoot1 = primes[0].RootForLength(currentL, isInverse: false),
            RowForwardRoot2 = primes[1].RootForLength(currentL, isInverse: false),
            RowForwardRoot3 = primes[2].RootForLength(currentL, isInverse: false),
            InverseRootM1 = applyTwiddleAfter ? primes[0].RootForLength(transformLength, isInverse: true) : 1u,
            InverseRootM2 = applyTwiddleAfter ? primes[1].RootForLength(transformLength, isInverse: true) : 1u,
            InverseRootM3 = applyTwiddleAfter ? primes[2].RootForLength(transformLength, isInverse: true) : 1u,
            ApplyTwiddleAfter = applyTwiddleAfter,
            MaxBlocks = maxBlocks,
            CurrentL = currentL
        };
    }
}
