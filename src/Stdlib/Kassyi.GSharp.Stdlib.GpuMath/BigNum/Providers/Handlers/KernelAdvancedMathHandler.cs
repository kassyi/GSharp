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

    // The twiddle factors of the cooperative NTT, kept per CUDA context, transform length and residue count.
    internal NttTwiddleCache Twiddles { get; } = new();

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
    bool IGpuAdvancedMathProvider.TryApproximateInverseSqrtLadderMega(GpuWorkspace workspace,
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, int marginWords, BigInteger seed)
    {
        CooperativeMegaKernelLauncher.InverseSqrtLadderMega(
            this, workspace, targetOperand, resultBuffer, seed, marginWords);
        return true;
    }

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
    /// <param name="exponent">
    /// The exponent. It is read back once to find its top set bit; the launches walk only the words up to that bit,
    /// 8 words per launch.
    /// </param>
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
        // The checks of the shape come first: a shape that cannot run does not wait for the stream to read the
        // exponent.
        ThrowIfModPowShapeInvalid(workspace, n, targetBits, blockDim);
        var plan = ReadModPowExponentPlan(workspace, exponent);
        RunModPowNttMegaKernel(
            workspace, targetOperand, resultBuffer, constant, reciprocalMod, exponent, in plan,
            n, targetBits, gridDim, blockDim, afterLaunches: null);
    }

    /// <summary>
    /// The entry point of the host controller of the NTT ModPow: runs the mega kernel with the walk over the exponent
    /// already planned by the caller, so that the caller gets the bit length of the exponent at the moment that
    /// suits it (together with the bit length of the modulus, in one wait for the stream). The parameters and the
    /// limits of <paramref name="blockDim"/> are those of <c>ExecuteModPowNttMegaKernel</c>.
    /// </summary>
    /// <param name="workspace">The workspace whose stream runs the kernel and that lends the scratch buffers.</param>
    /// <param name="targetOperand">The base of the power.</param>
    /// <param name="resultBuffer">The buffer that receives the power modulo <paramref name="constant"/>.</param>
    /// <param name="constant">The modulus.</param>
    /// <param name="reciprocalMod">The reciprocal of the modulus, scaled by <c>2^targetBits</c>.</param>
    /// <param name="exponent">The exponent the launches walk.</param>
    /// <param name="plan">The plan of <paramref name="exponent"/>, from <see cref="ModPowExponentPlan"/>.</param>
    /// <param name="n">The number of words of the modulus.</param>
    /// <param name="targetBits">The scale of <paramref name="reciprocalMod"/> in bits.</param>
    /// <param name="gridDim">The number of blocks of each launch.</param>
    /// <param name="blockDim">The number of threads per block.</param>
    /// <param name="afterLaunches">
    /// Called after the last launch has finished, while the scratch buffers of the kernel are still held; null in
    /// production. A test reads the state that the walk left in them.
    /// </param>
    internal void ExecuteModPowNttMegaKernelPlanned(
        GpuWorkspace workspace,
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, GpuBigUInt constant,
        GpuBigUInt reciprocalMod, GpuBigUInt exponent, in ModPowExponentPlan plan,
        int n, int targetBits, uint gridDim, uint blockDim,
        Action<ModPowIterationBuffers>? afterLaunches = null)
    {
        ThrowIfModPowShapeInvalid(workspace, n, targetBits, blockDim);
        RunModPowNttMegaKernel(
            workspace, targetOperand, resultBuffer, constant, reciprocalMod, exponent, in plan,
            n, targetBits, gridDim, blockDim, afterLaunches);
    }

    /// <summary>
    /// Throws when the block size or the transform of the ModPow mega kernel cannot run on this device: the checks that
    /// need no read of the device, so they run before any wait for the stream.
    /// </summary>
    private static void ThrowIfModPowShapeInvalid(GpuWorkspace workspace, int n, int targetBits, uint blockDim)
    {
        ThrowIfInvalidMegaKernelBlockDim(blockDim);

        var requiredLen = CooperativeMegaKernelLauncher.ModPowMegaProductWords(n, targetBits);
        var transformLength = CooperativeMegaKernelLauncher.TransformLengthFor16(requiredLen);
        ThrowIfStridedColumnBlockDimTooSmall(blockDim, transformLength);
        ThrowIfModPowBlockDimDoesNotFit(
            workspace, blockDim, CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(transformLength));
    }

    private void RunModPowNttMegaKernel(
        GpuWorkspace workspace,
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, GpuBigUInt constant,
        GpuBigUInt reciprocalMod, GpuBigUInt exponent, in ModPowExponentPlan plan,
        int n, int targetBits, uint gridDim, uint blockDim,
        Action<ModPowIterationBuffers>? afterLaunches)
    {
        var outWords = CooperativeMegaKernelLauncher.ModPowMegaProductWords(n, targetBits);
        var requiredLen = outWords;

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
        LaunchModPowChunks(workspace, ref ctx, plan, gridDim, blockDim, sharedMemBytes);
        afterLaunches?.Invoke(iteration);
    }

    /// <summary>
    /// Reads the bit length of the exponent (a device kernel and a copy of 64 bits, two words, that waits for the
    /// stream, ordered after the work that wrote the exponent) and plans the walk over its set bits. The words of the
    /// exponent, which can be a secret, never reach a host buffer.
    /// </summary>
    internal static ModPowExponentPlan ReadModPowExponentPlan(GpuWorkspace workspace, GpuBigUInt exponent) =>
        ModPowExponentPlan.FromBitLength(
            GSharpKernelProvider.Instance.KernelBasicMath.GetWideBitLength(workspace, exponent));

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
            TopWord = -1,
            TopBit = -1,
            StartWord = 0,
            EndWord = 0
        }
    };

    internal static void LaunchModPowChunks(
        GpuWorkspace workspace,
        ref GpuBigIntDivRemKernels.AotContexts.ModPowNtt ctx,
        in ModPowExponentPlan plan, uint gridDim, uint blockDim, uint sharedMemBytes)
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(
            ctx.Core.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount16);
        ctx.Exponent.TopWord = plan.TopWord;
        ctx.Exponent.TopBit = plan.TopBit;
        for (int launch = 0; launch < plan.LaunchCount; launch++)
        {
            var start = launch * ModPowExponentPlan.ChunkWords;
            ctx.Exponent.StartWord = start;
            ctx.Exponent.EndWord = (int)Math.Min((long)start + ModPowExponentPlan.ChunkWords, plan.EffectiveWords);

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
