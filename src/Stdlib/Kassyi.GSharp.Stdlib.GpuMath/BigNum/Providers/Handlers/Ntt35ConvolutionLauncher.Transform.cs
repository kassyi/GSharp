namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

// The launches of the tableless row, transpose and fused middle passes. Every launch works on the three primes at
// once: the grid has three rows and the blocks of row Y transform the buffer of prime Y + 1, so a transform takes as
// many launches as one prime did.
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

    private static void LaunchTransposeResidues(
        GpuWorkspace workspace,
        GpuBigUInt[] input,
        GpuBigUInt[] output,
        int width,
        int height)
    {
        var gridDimX = (uint)((width + 31) / 32);
        var gridDimY = (uint)((height + 31) / 32);
        GpuBigIntMulKernels.LaunchMultiplyNttTransposeResiduesKernelPtr(
            new GpuBigIntMulKernels.AotContexts.NttTransposeResidues
            {
                Residue1 = BuildTranspose(input[0], output[0], width, height),
                Residue2 = BuildTranspose(input[1], output[1], width, height),
                Residue3 = BuildTranspose(input[2], output[2], width, height)
            },
            gridDimX: gridDimX * gridDimY, gridDimY: PrimeRows, blockDimX: 256, blockDimY: 1,
            sharedMemBytes: 32 * 33 * 4, hStream: workspace.Stream);
    }

    private static GpuBigIntMulKernels.AotContexts.NttTranspose BuildTranspose(
        GpuBigUInt input, GpuBigUInt output, int width, int height) =>
        new() { Input = input.ToProxy(), Output = output.ToProxy(), Width = width, Height = height };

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
            Residue1 = BuildRow(primes[0], input[0], output[0], transformLength, currentL, maxBlocks, isInverse,
                applyTwiddleAfter),
            Residue2 = BuildRow(primes[1], input[1], output[1], transformLength, currentL, maxBlocks, isInverse,
                applyTwiddleAfter),
            Residue3 = BuildRow(primes[2], input[2], output[2], transformLength, currentL, maxBlocks, isInverse,
                applyTwiddleAfter)
        };
    }

    private static Ntt35TablelessKernels.AotContexts.NttTablelessRow BuildRow(
        PrimeModulusSpec spec,
        GpuBigUInt input,
        GpuBigUInt output,
        int transformLength,
        int currentL,
        int maxBlocks,
        bool isInverse,
        bool applyTwiddleAfter) =>
        new()
        {
            InputBuffer = input.ToProxy(),
            OutputBuffer = output.ToProxy(),
            RowRoot = spec.RootForLength(currentL, isInverse),
            RootM = applyTwiddleAfter ? spec.RootForLength(transformLength, isInverse) : 1u,
            P = spec.Prime,
            Pm = spec.BarrettMagic,
            ApplyTwiddleAfter = applyTwiddleAfter,
            MaxBlocks = maxBlocks,
            CurrentL = currentL
        };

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
            Residue1 = BuildFusedMiddleSquare(primes[0], input[0], output[0], transformLength, currentL, maxBlocks,
                applyTwiddleAfter),
            Residue2 = BuildFusedMiddleSquare(primes[1], input[1], output[1], transformLength, currentL, maxBlocks,
                applyTwiddleAfter),
            Residue3 = BuildFusedMiddleSquare(primes[2], input[2], output[2], transformLength, currentL, maxBlocks,
                applyTwiddleAfter)
        };
    }

    private static Ntt35TablelessKernels.AotContexts.NttFusedMiddleSquare BuildFusedMiddleSquare(
        PrimeModulusSpec spec,
        GpuBigUInt input,
        GpuBigUInt output,
        int transformLength,
        int currentL,
        int maxBlocks,
        bool applyTwiddleAfter) =>
        new()
        {
            InputBuffer = input.ToProxy(),
            OutputBuffer = output.ToProxy(),
            RowForwardRoot = spec.RootForLength(currentL, isInverse: false),
            InverseRootM = applyTwiddleAfter ? spec.RootForLength(transformLength, isInverse: true) : 1u,
            P = spec.Prime,
            Pm = spec.BarrettMagic,
            ApplyTwiddleAfter = applyTwiddleAfter,
            MaxBlocks = maxBlocks,
            CurrentL = currentL
        };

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
            Residue1 = BuildFusedMiddleMultiply(primes[0], input[0], output[0], rightTransformed[0], transformLength,
                currentL, maxBlocks, applyTwiddleAfter),
            Residue2 = BuildFusedMiddleMultiply(primes[1], input[1], output[1], rightTransformed[1], transformLength,
                currentL, maxBlocks, applyTwiddleAfter),
            Residue3 = BuildFusedMiddleMultiply(primes[2], input[2], output[2], rightTransformed[2], transformLength,
                currentL, maxBlocks, applyTwiddleAfter)
        };
    }

    private static Ntt35TablelessKernels.AotContexts.NttFusedMiddleMultiply BuildFusedMiddleMultiply(
        PrimeModulusSpec spec,
        GpuBigUInt input,
        GpuBigUInt output,
        GpuBigUInt rightTransformed,
        int transformLength,
        int currentL,
        int maxBlocks,
        bool applyTwiddleAfter) =>
        new()
        {
            InputBuffer = input.ToProxy(),
            OutputBuffer = output.ToProxy(),
            RightTransformed = rightTransformed.ToProxy(),
            RowForwardRoot = spec.RootForLength(currentL, isInverse: false),
            InverseRootM = applyTwiddleAfter ? spec.RootForLength(transformLength, isInverse: true) : 1u,
            P = spec.Prime,
            Pm = spec.BarrettMagic,
            ApplyTwiddleAfter = applyTwiddleAfter,
            MaxBlocks = maxBlocks,
            CurrentL = currentL
        };
}
