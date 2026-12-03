using System.Collections.Concurrent;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Dispatches advanced arbitrary-precision arithmetic operations (NTT multiplication, Lehmer GCD, iterative reciprocal/rsqrt solvers) to GPU device kernels.
/// </summary>
/// <remarks>
/// <para>
/// <b>[WHY]:</b> Houses high-complexity GPU kernel orchestrations, including twiddle factor caches for NTT convolution
/// and GPU-side Lehmer GCD reduction loops, isolated from basic arithmetic primitives.
/// </para>
/// <para>
/// <b>Zero-Allocation:</b> Scratch memory for intermediate NTT and division passes is acquired through <see cref="GpuWorkspace"/> buffer pooling.
/// </para>
/// </remarks>
public sealed class KernelAdvancedMathHandler : IGpuAdvancedMathProvider
{
    // An estimate within one step of floor(sqrt(a)) needs one; the rest is a safety margin before the status reports a
    // failure.
    private const int SqrtCorrectionMaxSteps = 4;

    // The twiddle factors of the cooperative NTT per CUDA context, transform length and number of residue columns.
    // Device memory belongs to the context it was allocated in, and this handler serves every workspace, isolated
    // contexts included, so the key holds the number of the context the upload allocates in (0 in CPU fallback mode,
    // where the pointers are host addresses). A kernel of two columns and one of three keep tables of their own: the
    // three-column kernels run at half the length of the two-column one, so a shared entry would hold a table that
    // one of its users never reads.
    private readonly ConcurrentDictionary<(long ContextId, int Length, int ResidueCount), Lazy<TwiddleCache>>
        _twiddleCache = new();

    /// <inheritdoc />
    public void Mul(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand,
        GpuBigUInt resultBuffer)
    {
        ScalarResultWidth.ThrowIfNarrower(leftOperand, resultBuffer);
        GpuBigIntScalarKernels.LaunchScalarMulKernelPtr(
            leftOperand.ToProxy(), rightOperand, resultBuffer.ToProxy(), leftOperand.NumWords,
            resultBuffer.NumWords, workspace.CorrectionStatusProxy,
            gridDimX: 1, blockDimX: ScalarResultWidth.BlockSize(leftOperand), hStream: workspace.Stream);
        workspace.CorrectionStatus?.MarkPending();
    }

    /// <inheritdoc />
    public void Mul(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer)
    {
        var isSquaring = leftOperand.DevicePointer == rightOperand.DevicePointer
                         && leftOperand.NumWords == rightOperand.NumWords;
        if (isSquaring)
        {
            using var scratch = Ntt35ConvolutionLauncher.NttSquareScratch.Rent(workspace, leftOperand.NumWords);
            Ntt35ConvolutionLauncher.Square(workspace, leftOperand, resultBuffer, scratch);
            return;
        }

        using var productScratch =
            Ntt35ConvolutionLauncher.NttMultiplyScratch.Rent(workspace, leftOperand.NumWords + rightOperand.NumWords);
        Ntt35ConvolutionLauncher.Multiply(workspace, leftOperand, rightOperand, resultBuffer, productScratch);
    }

    /// <summary>
    /// Multiplies <paramref name="leftOperand"/> by <paramref name="rightOperand"/> into <paramref name="resultBuffer"/> by
    /// 3-prime 35-bit NTT, using only the buffers of <paramref name="scratch"/>: the call allocates nothing.
    /// </summary>
    internal void Multiply(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer, Ntt35ConvolutionLauncher.NttMultiplyScratch scratch) =>
        Ntt35ConvolutionLauncher.Multiply(workspace, leftOperand, rightOperand, resultBuffer, scratch);

    /// <summary>
    /// Squares <paramref name="operand"/> into <paramref name="resultBuffer"/> by tableless 3-prime 35-bit NTT with
    /// fused shared-memory middle passes and coalesced Garner CRT3 carry resolution, allocating nothing.
    /// </summary>
    internal void Square(GpuWorkspace workspace, GpuBigUInt operand, GpuBigUInt resultBuffer,
        Ntt35ConvolutionLauncher.NttProductScratch scratch) =>
        Ntt35ConvolutionLauncher.Square(workspace, operand, resultBuffer, scratch);

    /// <inheritdoc />
    public void Gcd(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand,
        GpuBigUInt resultBuffer)
    {
        var numWords = leftOperand.NumWords;
        using var a = new GpuBigUInt(workspace, numWords);
        using var b = new GpuBigUInt(workspace, numWords);
        workspace.Provider.CopyDeviceToDevice(a.DevicePointer, leftOperand.DevicePointer, numWords, workspace.Stream);
        workspace.Provider.CopyDeviceToDevice(b.DevicePointer, rightOperand.DevicePointer, numWords, workspace.Stream);

        if (a.CompareTo(b) < 0)
        {
            using var t = workspace.RentTemp(numWords);
            workspace.Provider.CopyDeviceToDevice(t.DevicePointer, a.DevicePointer, numWords, workspace.Stream);
            workspace.Provider.CopyDeviceToDevice(a.DevicePointer, b.DevicePointer, numWords, workspace.Stream);
            workspace.Provider.CopyDeviceToDevice(b.DevicePointer, t.DevicePointer, numWords, workspace.Stream);
        }

        using var r = new GpuBigUInt(workspace, numWords);
        using var newA = new GpuBigUInt(workspace, numWords);
        using var newB = new GpuBigUInt(workspace, numWords);
        using var statusBuf = workspace.RentTemp(1);

        while (!b.IsZero())
        {
            workspace.Provider.WriteWord(statusBuf.DevicePointer, 0, 0, workspace.Stream); // 0 = Running

            // Execute Lehmer GCD loop entirely on GPU up to 1000 iterations per launch
            unsafe
            {
                var ctx = new GpuBigIntGcdKernels.AotContexts.LehmerGcdContext
                {
                    A = (uint*)a.DevicePointer,
                    B = (uint*)b.DevicePointer,
                    NewA = (uint*)newA.DevicePointer,
                    NewB = (uint*)newB.DevicePointer,
                    Status = (int*)statusBuf.DevicePointer,
                    NumWords = numWords,
                    MaxIterations = 1000
                };
                GpuBigIntGcdKernels.LaunchExecuteLehmerGcdMacroKernel(
                    ctx,
                    gridDimX: 1, blockDimX: 1, hStream: workspace.Stream);
            }

            var status = (int)workspace.Provider.ReadWord(statusBuf.DevicePointer, stream: workspace.Stream);

            if (status == 2)
            {
                break; // Finished (b == 0)
            }

            // Fallback: Need Mod due to overflow, size mismatch, or negative intermediate
            GpuBigIntDivRem.Mod(a, b, r);
            workspace.Provider.CopyDeviceToDevice(a.DevicePointer, b.DevicePointer, numWords, workspace.Stream);
            workspace.Provider.CopyDeviceToDevice(b.DevicePointer, r.DevicePointer, numWords, workspace.Stream);
        }

        workspace.Provider.CopyDeviceToDevice(resultBuffer.DevicePointer, a.DevicePointer, numWords, workspace.Stream);
    }

    /// <inheritdoc />
    public unsafe void ModInverse(GpuWorkspace workspace, GpuBigUInt value, GpuBigUInt modulus, GpuBigUInt resultBuffer)
    {
        var numWords = value.NumWords;

        var hostVal0 = workspace.Provider.ReadWord(value.DevicePointer, stream: workspace.Stream);
        var hostMod0 = workspace.Provider.ReadWord(modulus.DevicePointer, stream: workspace.Stream);

        if ((hostVal0 & 1) == 0 && (hostMod0 & 1) == 0)
        {
            throw new ArithmeticException("ModInverse failed: The two numbers are not coprime (GCD is at least 2).");
        }

        if ((hostMod0 & 1) == 0)
        {
            // Binary GCD algorithm requires an odd modulus.
            // Fall back to host-orchestrated Euclidean algorithm.
            ModInverseHostLoopController.Execute(workspace, value, modulus, resultBuffer);
            return;
        }

        using var u = workspace.RentTemp(numWords);
        using var v = workspace.RentTemp(numWords);
        using var x1 = workspace.RentTemp(numWords);
        using var x2 = workspace.RentTemp(numWords);
        using var statusBuf = workspace.RentTemp(1);

        workspace.Provider.CopyDeviceToDevice(u.DevicePointer, value.DevicePointer, numWords, workspace.Stream);
        workspace.Provider.CopyDeviceToDevice(v.DevicePointer, modulus.DevicePointer, numWords, workspace.Stream);

        workspace.Provider.WriteWord(x1.DevicePointer, 0, 1, workspace.Stream);

        // Max iterations for binary GCD is up to 4 * bits
        int maxIterations = numWords * 32 * 4 + 100;

        var ctx = new GpuBigIntGcdKernels.AotContexts.ExtendedBinaryGcdContext
        {
            M = (uint*)modulus.DevicePointer,
            U = (uint*)u.DevicePointer,
            V = (uint*)v.DevicePointer,
            X1 = (uint*)x1.DevicePointer,
            X2 = (uint*)x2.DevicePointer,
            Status = (int*)statusBuf.DevicePointer,
            NumWords = numWords,
            MaxIterations = maxIterations
        };
        GpuBigIntGcdKernels.LaunchExecuteExtendedBinaryGcdMacroKernel(
            ctx,
            gridDimX: 1, blockDimX: 1, hStream: workspace.Stream);

        var statusHost = (int)workspace.Provider.ReadWord(statusBuf.DevicePointer, stream: workspace.Stream);

        switch (statusHost)
        {
            case 2:
                throw new ArithmeticException("ModInverse failed: The two numbers are not coprime (GCD is not 1).");
            case 0:
                throw new InvalidOperationException("ModInverse failed: Macro kernel did not converge within max iterations.");
            default:
                workspace.Provider.CopyDeviceToDevice(resultBuffer.DevicePointer, x1.DevicePointer, numWords,
                    workspace.Stream);
                break;
        }
    }

    /// <inheritdoc />
    public void InverseSqrtMega(GpuWorkspace workspace, GpuBigUInt targetOperand, GpuBigUInt resultBuffer,
        int marginWords, int actualBits, int iterations) =>
        CooperativeMegaKernelLauncher.InverseSqrtMega(
            this, workspace, targetOperand, resultBuffer, marginWords, actualBits, iterations, correctsToFloor: true);

    /// <inheritdoc />
    void IGpuAdvancedMathProvider.ApproximateInverseSqrtMega(GpuWorkspace workspace, GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer, int marginWords, int actualBits, int iterations) =>
        CooperativeMegaKernelLauncher.InverseSqrtMega(
            this, workspace, targetOperand, resultBuffer, marginWords, actualBits, iterations, correctsToFloor: false);

    /// <inheritdoc />
    public void SqrtFloorCorrection(GpuWorkspace workspace, GpuBigUInt operand, GpuBigUInt rootSquared,
        GpuBigUInt root, GpuBigUInt slack, GpuBigUInt trial)
    {
        // The kernel reads and writes these words without bounds checks, so the sizes are checked on the host.
        var slackWords = operand.NumWords + 1;
        if (rootSquared.NumWords != operand.NumWords || slack.NumWords < slackWords || trial.NumWords < slackWords
            || root.NumWords > operand.NumWords)
        {
            throw new ArgumentException(
                $"SqrtFloorCorrection needs r^2 of {operand.NumWords} words, slack and trial of {slackWords} words and a root of at most {operand.NumWords} words; got {rootSquared.NumWords}, {slack.NumWords}, {trial.NumWords} and {root.NumWords}.");
        }

        // One block: the correction runs on block 0 with block-wide barriers, without a host synchronization.
        GpuBigIntSqrtKernels.LaunchSqrtFloorCorrectionKernelPtr(operand.ToProxy(), rootSquared.ToProxy(),
            root.ToProxy(), slack.ToProxy(), trial.ToProxy(), operand.NumWords, root.NumWords,
            SqrtCorrectionMaxSteps, workspace.CorrectionStatusProxy, gridDimX: 1, blockDimX: 1024,
            hStream: workspace.Stream);
        workspace.CorrectionStatus?.MarkPending();
    }

    /// <inheritdoc />
    public void ReciprocalMega(GpuWorkspace workspace, GpuBigUInt targetOperand, GpuBigUInt resultBuffer,
        int marginWords, int iterations, int targetBits) =>
        CooperativeMegaKernelLauncher.ReciprocalMega(
            this, workspace, targetOperand, resultBuffer, iterations, targetBits);

    /// <summary>
    /// Executes the ModPow NTT MegaKernel.
    /// </summary>
    /// <param name="workspace">The workspace whose stream runs the kernel and that lends the scratch buffers.</param>
    /// <param name="targetOperand">The base of the power.</param>
    /// <param name="resultBuffer">The buffer that receives the power modulo <paramref name="constant"/>.</param>
    /// <param name="constant">The modulus.</param>
    /// <param name="reciprocalMod">
    /// The reciprocal of the modulus, scaled by <c>2^targetBits</c>, for Barrett reduction.
    /// </param>
    /// <param name="exponent">The exponent, read a few words per launch.</param>
    /// <param name="n">The number of words of the modulus.</param>
    /// <param name="targetBits">The scale of <paramref name="reciprocalMod"/> in bits.</param>
    /// <param name="gridDim">The number of blocks of each launch.</param>
    /// <param name="blockDim">
    /// The number of threads per block, which also sizes the block carries. Must be a positive multiple of 32 and at
    /// most 1024, at least 256 when the NTT transform is longer than 65536 points, and small enough for one block of
    /// the kernel to fit on a multiprocessor of the device (the registers of the kernel can make 1024 too large).
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="blockDim"/> is 0, exceeds 1024, is not a multiple of 32, is less than 256 when the NTT
    /// transform is longer than 65536 points, or is too large
    /// for one block of the kernel to fit on a multiprocessor of the device.
    /// </exception>
    public void ExecuteModPowNttMegaKernel(
        GpuWorkspace workspace,
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, GpuBigUInt constant,
        GpuBigUInt reciprocalMod, GpuBigUInt exponent,
        int n, int targetBits, uint gridDim, uint blockDim)
    {
        ThrowIfInvalidMegaKernelBlockDim(blockDim);

        var outWords = CooperativeMegaKernelLauncher.ModPowMegaProductWords(n, targetBits);
        var requiredLen = outWords;
        var transformLength = CooperativeMegaKernelLauncher.TransformLengthFor16(requiredLen);
        ThrowIfStridedColumnBlockDimTooSmall(blockDim, transformLength);
        ThrowIfModPowBlockDimDoesNotFit(
            workspace, blockDim, CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(transformLength));

        // The kernel resolves carries in chunks of one launch block (blockDim threads), not of a fixed size.
        using var buffers = new NttWorkspaceBuffers(
            workspace, NttWorkspaceBuffers.MegaKernelResidueCount16, requiredLen, outWords, (int)blockDim, this,
            rentsModulusSlot: true);
        using var iteration = ModPowIterationBuffers.Rent(workspace, outWords, n);

        // The kernel resolves the carries of its products (at most outWords words) in chunks of one launch block.
        ThrowIfBlockCarriesTooSmall(buffers.BlockCarries.NumWords, outWords, (int)blockDim);

        var sharedMemBytes = CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(buffers.TransformLength);
        var ctx = BuildModPowContext(
            targetOperand, resultBuffer, constant, reciprocalMod, exponent, n, targetBits,
            in buffers, in iteration);

        workspace.RecordModPowNttBlockDim(blockDim);
        LaunchModPowChunks(workspace, ref ctx, exponent.NumWords, gridDim, blockDim, sharedMemBytes);
    }

    private static GpuBigIntDivRemKernels.AotContexts.ModPowNtt BuildModPowContext(
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, GpuBigUInt constant,
        GpuBigUInt reciprocalMod, GpuBigUInt exponent, int n, int targetBits,
        in NttWorkspaceBuffers buffers, in ModPowIterationBuffers iteration) => new()
    {
        Core = new GpuBigIntDivRemKernels.AotContexts.NewtonRaphson
        {
            Operands = new GpuBigIntDivRemKernels.AotContexts.Operand
            {
                TargetOperand = targetOperand.ToProxy(),
                ResultBuffer = resultBuffer.ToProxy(),
                Constant = constant.ToProxy()
            },
            Dimensions = new GpuBigIntDivRemKernels.AotContexts.Dimension
            {
                NumberOfWords = n,
                TargetBits = targetBits,
                Iterations = 1
            },
            Ntt = new GpuBigIntDivRemKernels.AotContexts.Ntt
            {
                TransformLength = buffers.TransformLength,
                ResidueCount = buffers.ResidueCount,
                InverseLength1 = buffers.InverseLength1,
                InverseLength2 = buffers.InverseLength2,
                TwiddleFactors = new GpuBigIntDivRemKernels.AotContexts.TwiddleFactor
                {
                    Forward = buffers.Twiddle.Forward,
                    Inverse = buffers.Twiddle.Inverse
                }
            },
            Workspace = new GpuBigIntDivRemKernels.AotContexts.WorkspaceState
            {
                Iteration = iteration.ToIterationScratch(),
                NttScratch = buffers.ToDivRemScratch()
            },
            CarryBuffer = default
        },
        ReciprocalMod = reciprocalMod.ToProxy(),
        Exponent = new GpuBigIntDivRemKernels.AotContexts.ExponentSlice
        {
            Words = exponent.ToProxy(),
            TotalWords = exponent.NumWords,
            StartWord = 0,
            EndWord = 0
        }
    };

    internal static void LaunchModPowChunks(
        GpuWorkspace workspace,
        ref GpuBigIntDivRemKernels.AotContexts.ModPowNtt ctx,
        int totalWords, uint gridDim, uint blockDim, uint sharedMemBytes)
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(
            ctx.Core.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount16);
        const int ChunkWords = 8;
        for (int start = 0; start < totalWords; start += ChunkWords)
        {
            ctx.Exponent.StartWord = start;
            ctx.Exponent.EndWord = Math.Min(start + ChunkWords, totalWords);

            GpuBigIntDivRemKernels.LaunchModPowNttMegaKernelPtr(
                ctx,
                gridDimX: gridDim, blockDimX: blockDim, sharedMemBytes: sharedMemBytes,
                hStream: workspace.Stream);

            // Sync after each chunk to let the TDR watchdog reset; the wait also carries the correction status words.
            var status = workspace.CorrectionStatus?.BeginRead();
            try
            {
                CudaException.ThrowIfError(CudaDriverApi.cuStreamSynchronize(workspace.Stream));
            }
            catch
            {
                status?.AbandonRead();
                throw;
            }

            status?.EndRead();
            GpuKernelLoader.ThrowIfDeviceError();
        }
    }

    // --- cooperative MegaKernel support ---

    // The twiddle tables of one transform length: the table of each residue column's prime (as many words as the
    // length), back to back in prime order, forward and inverse.
    internal sealed class TwiddleCache
    {
        public GSharpArrayProxy Forward { get; init; }
        public GSharpArrayProxy Inverse { get; init; }
    }

    /// <summary>
    /// Returns the twiddle factors of transform length <paramref name="m"/> for a kernel of
    /// <paramref name="residueCount"/> residue columns (the tables of the first <paramref name="residueCount"/> NTT
    /// primes) in the context current for this thread, uploading them through <paramref name="workspace"/> the first
    /// time; a failed upload is not kept and frees what it allocated.
    /// </summary>
    internal TwiddleCache GetOrCreateTwiddleFactors(GpuWorkspace workspace, int m, int residueCount)
    {
        var key = (CudaModuleCache.CurrentContextId, m, residueCount);
        var lazy = _twiddleCache.GetOrAdd(key, k => new Lazy<TwiddleCache>(() =>
        {
            var (dForward, dInverse) = UploadTwiddles(workspace, k.Length, k.ResidueCount);
            try
            {
                workspace.Provider.SynchronizeStream(workspace.Stream);
            }
            catch
            {
                FreeTwiddles(workspace, dForward, dInverse);
                throw;
            }

            var words = k.ResidueCount * k.Length;
            return new TwiddleCache
            {
                Forward = new GSharpArrayProxy(dForward, words),
                Inverse = new GSharpArrayProxy(dInverse, words)
            };
        }));

        try
        {
            return lazy.Value;
        }
        catch
        {
            // Lazy keeps the exception; drop it so that the next call uploads again
            _twiddleCache.TryRemove(new KeyValuePair<(long, int, int), Lazy<TwiddleCache>>(key, lazy));
            throw;
        }
    }

    /// <summary>
    /// Forgets the twiddle factors of the context numbered <paramref name="contextId"/>, which is being destroyed; its
    /// device memory goes with the context.
    /// </summary>
    internal void ForgetContext(long contextId)
    {
        foreach (var key in _twiddleCache.Keys)
        {
            if (key.ContextId == contextId)
            {
                _twiddleCache.TryRemove(key, out _);
            }
        }
    }

    /// <summary>
    /// The number of (transform length, residue count) pairs with twiddle factors kept for the context numbered
    /// <paramref name="contextId"/>.
    /// </summary>
    internal int CountTwiddleFactors(long contextId)
    {
        var count = 0;
        foreach (var key in _twiddleCache.Keys)
        {
            if (key.ContextId == contextId)
            {
                count++;
            }
        }

        return count;
    }

    private static (IntPtr Forward, IntPtr Inverse) UploadTwiddles(GpuWorkspace workspace, int m, int residueCount)
    {
        var words = residueCount * m;
        var forward = new uint[words];
        var inverse = new uint[words];

        for (var residue = 0; residue < residueCount; residue++)
        {
            var spec = Ntt35ConvolutionLauncher.PrimeModulusSpec.All[residue];
            var prime = spec.Prime;
            var w = Ntt35ConvolutionLauncher.PrimeModulusSpec.ModPowScalar(
                spec.PrimitiveRoot, (prime - 1u) / (uint)m, prime);
            var iw = Ntt35ConvolutionLauncher.PrimeModulusSpec.ModPowScalar(w, prime - 2u, prime);

            ulong currentWeight = 1;
            ulong currentInverseWeight = 1;
            var tableStart = residue * m;
            for (var i = 0; i < m; i++)
            {
                forward[tableStart + i] = (uint)currentWeight;
                inverse[tableStart + i] = (uint)currentInverseWeight;
                currentWeight = (currentWeight * w) % prime;
                currentInverseWeight = (currentInverseWeight * iw) % prime;
            }
        }

        var dForward = workspace.Provider.AllocateMemory(words);
        var dInverse = IntPtr.Zero;
        try
        {
            dInverse = workspace.Provider.AllocateMemory(words);
            workspace.Provider.CopyHostToDevice(dForward, forward, words, workspace.Stream);
            workspace.Provider.CopyHostToDevice(dInverse, inverse, words, workspace.Stream);
            return (dForward, dInverse);
        }
        catch
        {
            FreeTwiddles(workspace, dForward, dInverse);
            throw;
        }
    }

    // Frees the tables of an upload that failed; a table that was never allocated is the null pointer.
    private static void FreeTwiddles(GpuWorkspace workspace, IntPtr forward, IntPtr inverse)
    {
        if (inverse != IntPtr.Zero)
        {
            workspace.Provider.FreeMemory(inverse);
        }

        workspace.Provider.FreeMemory(forward);
    }

    // --- Shared helpers ---

    /// <summary>
    /// Throws when a block-carry buffer holds fewer words than the carry kernel writes for the largest product.
    /// </summary>
    internal static void ThrowIfBlockCarriesTooSmall(int blockCarryWords, int maxProductWords, int chunkSize)
    {
        var carryCount = (maxProductWords + chunkSize - 1) / chunkSize;
        if (blockCarryWords < carryCount)
        {
            throw new InvalidOperationException(
                $"The NTT block-carry buffer holds {blockCarryWords} words, but a {maxProductWords}-word product resolved in {chunkSize}-word chunks writes {carryCount} carries.");
        }
    }

    /// <summary>
    /// Throws when <paramref name="blockDim"/> violates the warp-32 and 32-warp shared-memory limits of the
    /// cooperative mega-kernels.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>GpuBigIntNttKernels.ExecuteResolveNttCarriesBlocked</c> (<c>ResolveOverlapH</c> /
    /// <c>ComputeBlockCarryScan</c>) and <c>GpuBigIntKernels.DeviceAddSubAlignedParallel</c> use full-warp
    /// <c>Warp.ShuffleUpSync(0xFFFFFFFFu, ...)</c>, write per-warp carry/overlap state into <c>sharedH[warpId]</c> /
    /// <c>sharedCarry[warpId]</c> only when <c>laneId == 31</c>, and allocate <c>SharedMemory&lt;uint&gt;(32)</c>
    /// (at most 32 warps = 1024 threads, scanned across warp 0's 32 lanes).
    /// </para>
    /// <para>
    /// <paramref name="blockDim"/> == 0 divides by zero in <c>NttWorkspaceBuffers</c> and
    /// <see cref="ThrowIfBlockCarriesTooSmall"/>; a non-multiple of 32 leaves the last warp's slot uninitialized and
    /// silently corrupts carries across chunk boundaries; and &gt; 1024 overflows the 32-warp shared buffers.
    /// </para>
    /// </remarks>
    internal static void ThrowIfInvalidMegaKernelBlockDim(uint blockDim)
    {
        if (blockDim == 0
            || blockDim > CooperativeMegaKernelLauncher.MaxThreadsPerBlock
            || blockDim % CooperativeMegaKernelLauncher.WarpSize != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(blockDim),
                blockDim,
                $"MegaKernel blockDim must be a positive multiple of {CooperativeMegaKernelLauncher.WarpSize} " +
                $"and at most {CooperativeMegaKernelLauncher.MaxThreadsPerBlock}, got {blockDim}.");
        }
    }

    /// <summary>
    /// Minimum <c>blockDim</c> required by <c>TransposeTileBatches</c> (8 warps per 32x32 tile) when the NTT transform
    /// length exceeds <c>GpuBigIntNttKernels.StridedColumnMaxTransformLength</c>.
    /// </summary>
    internal const int StridedColumnMinBlockDim = 256;

    /// <summary>
    /// Throws when <paramref name="transformLength"/> uses <c>TransposeTileBatches</c> and <paramref name="blockDim"/>
    /// is smaller than <see cref="StridedColumnMinBlockDim"/>.
    /// </summary>
    /// <param name="blockDim">The threads per block requested for the launch.</param>
    /// <param name="transformLength">The 2-prime NTT transform length.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="transformLength"/> exceeds <c>GpuBigIntNttKernels.StridedColumnMaxTransformLength</c> and
    /// <paramref name="blockDim"/> is less than <see cref="StridedColumnMinBlockDim"/>.
    /// </exception>
    internal static void ThrowIfStridedColumnBlockDimTooSmall(uint blockDim, int transformLength)
    {
        if (transformLength > GpuBigIntNttKernels.StridedColumnMaxTransformLength
            && blockDim < StridedColumnMinBlockDim)
        {
            throw new ArgumentOutOfRangeException(
                nameof(blockDim),
                blockDim,
                $"MegaKernel blockDim must be at least {StridedColumnMinBlockDim} when transformLength " +
                $"{transformLength} exceeds {GpuBigIntNttKernels.StridedColumnMaxTransformLength}, got {blockDim}.");
        }
    }

    /// <summary>
    /// Throws when not even one block of <paramref name="blockDim"/> threads of the ModPow mega-kernel fits on a
    /// multiprocessor of the workspace's device, which a cooperative launch rejects (CUDA error 720) only after the
    /// buffers are rented.
    /// </summary>
    /// <param name="workspace">The workspace whose context and device the kernel runs on.</param>
    /// <param name="blockDim">The threads per block requested for the launch.</param>
    /// <param name="sharedMemBytes">The dynamic shared memory per block of the launch.</param>
    /// <exception cref="ArgumentOutOfRangeException">No block of <paramref name="blockDim"/> threads fits.</exception>
    private static void ThrowIfModPowBlockDimDoesNotFit(GpuWorkspace workspace, uint blockDim, uint sharedMemBytes)
    {
        using var scope = new GpuKernelLoader.CudaContextScope(workspace.IsolatedContext.Handle);
        var hfunc = GpuBigIntDivRemKernels.ResolveModPowNttMegaKernel();
        CudaException.ThrowIfError(
            CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(
                out var blocksPerSm, hfunc, (int)blockDim, sharedMemBytes));
        if (blocksPerSm < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(blockDim),
                blockDim,
                $"No block of {blockDim} threads of the ModPow mega-kernel fits on a multiprocessor of this device " +
                $"(registers and {sharedMemBytes} bytes of shared memory per block).");
        }
    }

    internal static void LaunchTranspose(GpuWorkspace workspace, GSharpArrayProxy input, GSharpArrayProxy output,
        int width, int height)
    {
        var gridDimX = (uint)((width + 31) / 32);
        var gridDimY = (uint)((height + 31) / 32);
        var totalGrid = gridDimX * gridDimY;
        GpuBigIntMulKernels.LaunchMultiplyNttTransposeKernelPtr(
            input, output, width, height,
            gridDimX: totalGrid, gridDimY: 1, blockDimX: 256, blockDimY: 1,
            sharedMemBytes: 32 * 33 * 4, hStream: workspace.Stream);
    }
}
