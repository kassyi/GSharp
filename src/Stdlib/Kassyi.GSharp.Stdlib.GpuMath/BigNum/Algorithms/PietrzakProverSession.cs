namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Owns a <see cref="PietrzakSchedule"/> and its <see cref="IPietrzakLeafStore"/> during a forward squaring chain,
/// recording leaf states and finalizing the dual-segment <see cref="FermatPrpProof"/> once the final Gerbicz-Li check passes.
/// </summary>
internal sealed class PietrzakProverSession : IChainLeafRecorder, IDisposable
{
    private readonly PietrzakSchedule _schedule;
    private readonly IPietrzakLeafStore _store;

    public PietrzakProverSession(FermatPrpProofHeader header, string? leafFilePath)
    {
        _schedule = new PietrzakSchedule(header);
        _store = CreateStore(_schedule, leafFilePath);
    }

    public long NextStopAfter(long iteration) => _schedule.NextLeafAfter(iteration);

    public void RecordIfLeaf(long iteration, ISquaringModulus modulus)
    {
        if (_schedule.TryGetLeafSlot(iteration, out var leafSlot))
        {
            _store.WriteSlot(leafSlot, modulus.ReadCanonical(SquaringRegister.State));
        }
    }

    public void PrepareRun(long startIteration)
    {
        if (startIteration <= 0)
        {
            _store.ResetLeaves();
            return;
        }

        for (var slot = 0; slot < _schedule.TotalLeafSlots; slot++)
        {
            var leafIteration = _schedule.GetLeafIteration(slot);
            if (leafIteration < startIteration && !_store.HasLeafSlot(slot))
            {
                throw new InvalidOperationException(
                    $"Cannot resume Pietrzak proof generation from iteration {startIteration}: leaf slot {slot} at iteration {leafIteration} was not recorded in the leaf store. Configure FermatPrpOptions.ProofLeafFile to persist leaves across restarts.");
            }
        }
    }

    public FermatPrpProof FinalizeProof(ISquaringModulus modulus, PietrzakClaim endpoints)
    {
        ThrowIfLeafMissing();

        // The tree is folded on raw residues; what the proof states and hashes is in the signed form |x|, which the
        // verifier recomputes up to sign. The raw and the signed form are the same element of Z_N^* / {+-1}, so folding
        // either gives the same |x|.
        var math = new PietrzakArithmetic(modulus);
        var words = _schedule.ResidueWords;
        var copies = PietrzakSchedule.Repetitions;
        var leafCount = _schedule.SegmentLeafCount;
        var residueE = math.Abs(endpoints.X);
        var residueK = math.Abs(endpoints.Y);

        // The claims start as the two segments: a_0 -> u_E and b_0 -> u_K, with a_0 and b_0 the first leaf of each.
        var leaf = new uint[words];
        _store.ReadSlot(0, leaf);
        var segmentA = math.Abs(leaf);
        leaf = new uint[words];
        _store.ReadSlot(leafCount, leaf);
        uint[][] xs = [segmentA, math.Abs(leaf)];
        uint[][] ys = [residueE, residueK];

        var witnesses = new ReadOnlyMemory<uint>[_schedule.WitnessCount];
        var witnessCount = 0;
        for (var round = 0; round < _schedule.ProofPower; round++)
        {
            var m = xs.Length;
            var half = leafCount >> (round + 1);
            var rawWitnesses = new uint[m][];
            var signedWitnesses = new uint[m][];
            for (var l = 0; l < m; l++)
            {
                rawWitnesses[l] = new uint[words];
                _store.ReadSlot(SlotOf(round, l, half), rawWitnesses[l]);
                signedWitnesses[l] = math.Abs(rawWitnesses[l]);
                witnesses[witnessCount++] = signedWitnesses[l];
            }

            if (round == _schedule.ProofPower - 1)
            {
                break;
            }

            var challenges = new ulong[copies * m];
            _schedule.DeriveRoundChallenges(round, xs, ys, signedWitnesses, challenges);
            FoldArrays(math, round, half, challenges);

            var nextXs = new uint[copies][];
            var nextYs = new uint[copies][];
            math.FoldClaims(xs, ys, signedWitnesses, challenges, nextXs, nextYs);
            xs = nextXs;
            ys = nextYs;
        }

        return new FermatPrpProof(_schedule.Header, residueE, residueK, witnesses);
    }

    /// <summary>
    /// Returns the slot of residue <paramref name="index"/> of array <paramref name="array"/> in <paramref name="round"/>:
    /// round 0 reads the two segments of leaves (arrays 0 and 1), later rounds the folded copies in the workspace.
    /// </summary>
    private int SlotOf(int round, int array, int index) =>
        round == 0 ? array * _schedule.SegmentLeafCount + index : _schedule.GetWorkSlot(array, index);

    /// <summary>
    /// Folds the <c>m</c> arrays of <paramref name="round"/> (length <c>2 * half</c>) into the <c>rho</c> workspace
    /// arrays of length <paramref name="half"/>: <c>W'_i[j] = W_(i mod m)[j + half] * prod_l W_l[j]^c[i][l]</c>. The
    /// workspace copies are written in place; every <c>j</c> reads before it writes and no other <c>j</c> reads its slots.
    /// </summary>
    private void FoldArrays(PietrzakArithmetic math, int round, int half, ReadOnlySpan<ulong> challenges)
    {
        var words = _schedule.ResidueWords;
        var copies = PietrzakSchedule.Repetitions;
        var m = challenges.Length / copies;
        var lower = new uint[m][];
        var upper = new uint[m][];
        for (var l = 0; l < m; l++)
        {
            lower[l] = new uint[words];
            upper[l] = new uint[words];
        }

        var folded = new uint[copies][];
        for (var j = 0; j < half; j++)
        {
            for (var l = 0; l < m; l++)
            {
                _store.ReadSlot(SlotOf(round, l, j), lower[l]);
                _store.ReadSlot(SlotOf(round, l, j + half), upper[l]);
            }

            for (var i = 0; i < copies; i++)
            {
                var acc = upper[i % m];
                for (var l = 0; l < m; l++)
                {
                    acc = math.MulPow64(lower[l], challenges[i * m + l], acc);
                }

                folded[i] = acc;
            }

            for (var i = 0; i < copies; i++)
            {
                _store.WriteSlot(_schedule.GetWorkSlot(i, j), folded[i]);
            }
        }
    }

    public void Flush() => _store.Flush();

    public void Dispose()
    {
        if (_store != null)
        {
            _store.Dispose();
        }
    }

    private void ThrowIfLeafMissing()
    {
        for (var slot = 0; slot < _schedule.TotalLeafSlots; slot++)
        {
            if (!_store.HasLeafSlot(slot))
            {
                var iteration = _schedule.GetLeafIteration(slot);
                throw new InvalidOperationException(
                    $"Pietrzak finalization is missing leaf slot {slot} (iteration {iteration}).");
            }
        }
    }

    private static IPietrzakLeafStore CreateStore(PietrzakSchedule schedule, string? leafFilePath) =>
        leafFilePath != null
            ? new FilePietrzakLeafStore(leafFilePath, schedule)
            : new MemoryPietrzakLeafStore(schedule);
}
