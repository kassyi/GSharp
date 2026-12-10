namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Verifies dual-segment batched <see cref="FermatPrpProof"/> instances in the signed form <c>|x|</c>
/// (<see cref="SignedResidueForm"/>): a residue above <c>(N - 1) / 2</c> is rejected, and every claim is reduced to
/// <c>|x|</c> before it is hashed or compared.
/// </summary>
internal static class PietrzakProofVerifier
{
    /// <summary>Verifies <paramref name="proof"/> with the order rule at <see cref="HalfOrderSmoothPart.PrimeBound"/>.</summary>
    public static FermatPrpVerificationResult Verify(FermatPrpProof proof) =>
        Verify(proof, HalfOrderSmoothPart.PrimeBound);

    /// <summary>
    /// Verifies <paramref name="proof"/> with the order rule at <paramref name="primeBound"/>. Only tests pass another
    /// bound than <see cref="HalfOrderSmoothPart.PrimeBound"/>, so that an exponent whose half order has a prime factor
    /// above a small bound can be forged and refused without the trial division of the full bound.
    /// </summary>
    public static FermatPrpVerificationResult Verify(FermatPrpProof proof, int primeBound)
    {
        ArgumentNullException.ThrowIfNull(proof);
        var stopwatch = Stopwatch.StartNew();
        var header = proof.Header;

        if (ValidateMetadata(proof) is { } metadataError)
        {
            return FermatPrpVerificationResult.Invalid(0, stopwatch.Elapsed, metadataError);
        }

        using var modulus = FermatModulusHelper.CreateModulus(header.E, GpuKernelLoader.IsCpuFallbackMode);
        var math = new PietrzakArithmetic(modulus);
        if (ValidateResidues(proof, modulus, math) is { } residueError)
        {
            return FermatPrpVerificationResult.Invalid(0, stopwatch.Elapsed, residueError);
        }

        var schedule = new PietrzakSchedule(header);
        var uE = proof.ResidueE.Span;
        var uK = proof.ResidueK.Span;

        var startWords = FermatModulusHelper.StartWords(header.E, header.Base, header.ResidueWords);
        var a0 = math.SquareFrom(startWords, schedule.Remainder);
        var b0 = math.SquareFrom(uE, 1 + schedule.Remainder);

        // Round 0 folds the two segment claims (a_0 -> u_E and b_0 -> u_K); every later round folds the rho copies.
        uint[][] xs = [math.Abs(a0), math.Abs(b0)];
        uint[][] ys = [uE.ToArray(), uK.ToArray()];
        var witnessIndex = 0;
        for (var round = 0; round < schedule.ProofPower; round++)
        {
            var m = xs.Length;
            var witnesses = new uint[m][];
            for (var j = 0; j < m; j++)
            {
                witnesses[j] = proof.Witnesses[witnessIndex++].ToArray();
            }

            var challenges = new ulong[PietrzakSchedule.Repetitions * m];
            schedule.DeriveRoundChallenges(round, xs, ys, witnesses, challenges);
            var nextXs = new uint[PietrzakSchedule.Repetitions][];
            var nextYs = new uint[PietrzakSchedule.Repetitions][];
            math.FoldClaims(xs, ys, witnesses, challenges, nextXs, nextYs);
            xs = nextXs;
            ys = nextYs;
        }

        // Each copy is checked on its own. Checking a random combination of them would bring the chance of an error of
        // order q back to 1 / q, which is what the copies are there to remove.
        for (var copy = 0; copy < xs.Length; copy++)
        {
            var finalX = math.Abs(math.SquareFrom(xs[copy], schedule.StepSize));
            if (IsZero(finalX) || IsZero(ys[copy]) || !finalX.AsSpan().SequenceEqual(ys[copy]))
            {
                return FermatPrpVerificationResult.Invalid(
                    math.Squarings,
                    stopwatch.Elapsed,
                    $"Final Pietrzak check X^(2^d) == Y (mod N) failed for copy {copy}.");
            }
        }

        var verdict = math.ComputeEndpointVerdict(proof);
        if (!verdict.IsProbablePrime && IsOrderRuleViolated(proof, verdict, primeBound, ref math, out var smoothPart))
        {
            return FermatPrpVerificationResult.Invalid(
                math.Squarings,
                stopwatch.Elapsed,
                $"The claimed residue a^(N-1) has an order that divides {smoothPart}, the part of (N - 1) / 2 made of " +
                $"primes up to {primeBound}. Such a proof cannot be told from a forged one; run the test again with another base.");
        }

        return FermatPrpVerificationResult.Valid(verdict, math.Squarings, stopwatch.Elapsed);
    }

    /// <summary>
    /// Returns whether a composite verdict rests on a claimed <c>a^(N-1)</c> of small order. A prover who claims
    /// <c>u_K * h</c> for an element <c>h</c> of odd order <c>q</c> gets its halving checks through with probability
    /// <c>1 / q</c> per try, so the claim <c>|u_K * a^10| != u_E</c> alone proves nothing. Raising both sides to
    /// <see cref="HalfOrderSmoothPart"/> removes every <c>h</c> whose order has only prime factors up to the bound:
    /// when <c>N</c> is prime the two powers are equal, so equal powers mean the verdict cannot be trusted.
    /// </summary>
    private static bool IsOrderRuleViolated(
        FermatPrpProof proof,
        in PietrzakEndpointVerdict verdict,
        int primeBound,
        ref PietrzakArithmetic math,
        out BigInteger smoothPart)
    {
        smoothPart = HalfOrderSmoothPart.Of(proof.E, primeBound);
        if (smoothPart.IsOne)
        {
            return false;
        }

        var verdictPower = math.PowAbs(verdict.Residue, smoothPart);
        var endpointPower = math.PowAbs(proof.ResidueE.Span, smoothPart);
        return verdictPower.AsSpan().SequenceEqual(endpointPower);
    }

    private static string? ValidateMetadata(FermatPrpProof proof)
    {
        var header = proof.Header;
        if (header.E < QuadraticFoldModulus.MinExponent || header.E > FermatAlgorithm.MaxExponent)
        {
            return $"Exponent E = {header.E} is outside [{QuadraticFoldModulus.MinExponent}, {FermatAlgorithm.MaxExponent}].";
        }

        if (header.Base < 2)
        {
            return $"Base {header.Base} must be at least 2.";
        }

        if (header.ProofPower < 1 || header.ProofPower > FermatPrpProof.MaxProofPower || (1L << header.ProofPower) > header.E)
        {
            return $"ProofPower {header.ProofPower} must be in [1, {FermatPrpProof.MaxProofPower}] with 2^ProofPower <= E ({header.E}).";
        }

        var expectedWords = QuadraticFoldModulus.WordsOf(header.E);
        if (header.ResidueWords != expectedWords)
        {
            return $"ResidueWords {header.ResidueWords} does not match expected {expectedWords}.";
        }

        var expectedWitnesses = new PietrzakSchedule(header).WitnessCount;
        if (proof.Witnesses.Count != expectedWitnesses)
        {
            return $"Expected {expectedWitnesses} witnesses for ProofPower {header.ProofPower}, got {proof.Witnesses.Count}.";
        }

        if (header.E <= QuadraticHostModulus.MaxExponent && FermatModulusHelper.IsTrivialBase(header.E, header.Base, out _, out _))
        {
            return $"Base {header.Base} is trivial modulo N({header.E}).";
        }

        if (FermatModulusHelper.SmallDivisor(header.E, header.Base) is { } divisor)
        {
            return $"Base {header.Base} shares divisor {divisor} with N({header.E}).";
        }

        return null;
    }

    private static string? ValidateResidues(FermatPrpProof proof, ISquaringModulus modulus, in PietrzakArithmetic math)
    {
        var words = proof.ResidueWords;
        if (!IsNonZeroSignedResidue(proof.ResidueE.Span, words, modulus, math))
        {
            return "ResidueE must be a non-zero residue in the signed form, at most (N - 1) / 2.";
        }

        if (!IsNonZeroSignedResidue(proof.ResidueK.Span, words, modulus, math))
        {
            return "ResidueK must be a non-zero residue in the signed form, at most (N - 1) / 2.";
        }

        for (var t = 0; t < proof.Witnesses.Count; t++)
        {
            if (!IsNonZeroSignedResidue(proof.Witnesses[t].Span, words, modulus, math))
            {
                return $"Witness mu_{t} must be a non-zero residue in the signed form, at most (N - 1) / 2.";
            }
        }

        return null;
    }

    private static bool IsNonZeroSignedResidue(
        ReadOnlySpan<uint> words,
        int expectedWords,
        ISquaringModulus modulus,
        in PietrzakArithmetic math) =>
        words.Length == expectedWords && !IsZero(words) && modulus.IsBelowModulus(words) && math.IsSigned(words);

    private static bool IsZero(ReadOnlySpan<uint> words)
    {
        for (var i = 0; i < words.Length; i++)
        {
            if (words[i] != 0)
            {
                return false;
            }
        }

        return true;
    }
}
