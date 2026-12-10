namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Wraps an <see cref="ISquaringModulus"/> for Pietrzak tree folding and verification while counting modular squarings
/// and preserving <see cref="SquaringRegister.State"/> during prover finalization. Claims, witnesses and endpoints are
/// stated in the signed form <c>|x|</c> (<see cref="SignedResidueForm"/>).
/// </summary>
internal struct PietrzakArithmetic(ISquaringModulus modulus)
{
    private const int ChallengeSquarings = 63;

    private readonly SignedResidueForm _signed = new(modulus.GetModulus(), modulus.Words);

    public long Squarings { get; private set; }

    /// <summary>Returns <c>|x| = min(x, N - x)</c>.</summary>
    public readonly uint[] Abs(uint[] words) => _signed.Abs(words);

    /// <summary>Returns whether a residue below <c>N</c> is in the signed form (at most <c>(N - 1) / 2</c>).</summary>
    public readonly bool IsSigned(ReadOnlySpan<uint> words) => _signed.IsSigned(words);

    public uint[] SquareFrom(ReadOnlySpan<uint> startWords, int squarings)
    {
        modulus.Write(SquaringRegister.State, startWords);
        if (squarings > 0)
        {
            modulus.SquareState(squarings);
            Squarings += squarings;
        }

        return modulus.ReadCanonical(SquaringRegister.State);
    }

    /// <summary>
    /// Computes <c>baseWords^exponent * factorWords mod N</c> for an exponent with bit 63 set, using only
    /// <see cref="SquaringRegister.CheckAux"/>, <see cref="SquaringRegister.CheckD"/> and
    /// <see cref="SquaringRegister.Verdict"/> so chain registers remain untouched.
    /// </summary>
    public uint[] MulPow64(ReadOnlySpan<uint> baseWords, ulong exponent, ReadOnlySpan<uint> factorWords)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(exponent, 1UL << ChallengeSquarings);
        modulus.Write(SquaringRegister.CheckAux, baseWords);
        modulus.Copy(SquaringRegister.Verdict, SquaringRegister.CheckAux);

        for (var bit = ChallengeSquarings - 1; bit >= 0; bit--)
        {
            modulus.Square(SquaringRegister.Verdict, 1);
            if (((exponent >> bit) & 1) != 0)
            {
                modulus.Multiply(SquaringRegister.Verdict, SquaringRegister.Verdict, SquaringRegister.CheckAux);
            }
        }

        Squarings += ChallengeSquarings;
        modulus.Write(SquaringRegister.CheckD, factorWords);
        modulus.Multiply(SquaringRegister.Verdict, SquaringRegister.Verdict, SquaringRegister.CheckD);
        return modulus.ReadCanonical(SquaringRegister.Verdict);
    }

    /// <summary>
    /// Folds <c>m</c> claims <c>(X_j, Y_j)</c> and their witnesses <c>mu_j</c> into
    /// <see cref="PietrzakSchedule.Repetitions"/> new claims: copy <c>i</c> is
    /// <c>(|mu_(i mod m) * prod_j X_j^c[i][j]|, |Y_(i mod m) * prod_j mu_j^c[i][j]|)</c> with <c>c[i][j]</c> at
    /// <c>challenges[i * m + j]</c>. The prover and the verifier both call it.
    /// </summary>
    /// <remarks>
    /// Each copy uses its own row of challenges, and a row draws on every column, so an error of order <c>q</c> in
    /// any one claim is cancelled in a copy only when that row hits one residue mod <c>q</c> (probability about
    /// <c>1 / q</c> per copy, <c>q^-rho</c> for all copies). Copy <c>i</c> starts from the witness and the right end of
    /// claim <c>i mod m</c> so that, with <c>rho &gt;= m</c>, every claim has a copy that no other claim's error can hide.
    /// </remarks>
    public void FoldClaims(
        ReadOnlySpan<uint[]> xs,
        ReadOnlySpan<uint[]> ys,
        ReadOnlySpan<uint[]> witnesses,
        ReadOnlySpan<ulong> challenges,
        uint[][] nextXs,
        uint[][] nextYs)
    {
        var m = xs.Length;
        for (var i = 0; i < PietrzakSchedule.Repetitions; i++)
        {
            var left = witnesses[i % m];
            var right = ys[i % m];
            for (var j = 0; j < m; j++)
            {
                var challenge = challenges[i * m + j];
                left = MulPow64(xs[j], challenge, left);
                right = MulPow64(witnesses[j], challenge, right);
            }

            nextXs[i] = Abs(left);
            nextYs[i] = Abs(right);
        }
    }

    /// <summary>
    /// Compares <c>|u_K * a^10|</c> with <c>u_E</c>. The signed form leaves the sign of <c>a^(N-1)</c> open, which
    /// loses nothing: <c>a^(N-1) = -1 (mod N)</c> would need every prime factor <c>p</c> of <c>N</c> to have
    /// <c>p = 1 (mod 4)</c>, but <c>N = 3 (mod 4)</c> for <c>E &gt;= 2</c>, and <c>N(1) = 17</c> is prime.
    /// </summary>
    public PietrzakEndpointVerdict ComputeEndpointVerdict(FermatPrpProof proof)
    {
        var uE = proof.ResidueE.Span;
        var uK = proof.ResidueK.Span;
        modulus.Write(SquaringRegister.Final, uK);
        modulus.Write(SquaringRegister.Constant, FermatModulusHelper.ConstantWords(proof.E, proof.Base, modulus, proof.ResidueWords));
        modulus.Multiply(SquaringRegister.Verdict, SquaringRegister.Final, SquaringRegister.Constant);
        var verdictResidue = Abs(modulus.ReadCanonical(SquaringRegister.Verdict));
        return new PietrzakEndpointVerdict(
            verdictResidue.AsSpan().SequenceEqual(uE),
            FermatModulusHelper.Low64(verdictResidue),
            FermatModulusHelper.Low64(uE),
            verdictResidue);
    }

    /// <summary>
    /// Returns <c>|x^exponent|</c> for a residue <paramref name="words"/> in the signed form, reading the exponent from
    /// its top bit and using only <see cref="SquaringRegister.CheckAux"/> and <see cref="SquaringRegister.Verdict"/> so
    /// that chain registers remain untouched. Costs <c>bitLength(exponent) - 1</c> squarings.
    /// </summary>
    public uint[] PowAbs(ReadOnlySpan<uint> words, BigInteger exponent)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exponent.Sign);
        if (exponent.IsOne)
        {
            return Abs(words.ToArray());
        }

        modulus.Write(SquaringRegister.CheckAux, words);
        modulus.Copy(SquaringRegister.Verdict, SquaringRegister.CheckAux);

        var bits = (int)exponent.GetBitLength();
        for (var bit = bits - 2; bit >= 0; bit--)
        {
            modulus.Square(SquaringRegister.Verdict, 1);
            if (!((exponent >> bit) & BigInteger.One).IsZero)
            {
                modulus.Multiply(SquaringRegister.Verdict, SquaringRegister.Verdict, SquaringRegister.CheckAux);
            }
        }

        Squarings += bits - 1;
        return Abs(modulus.ReadCanonical(SquaringRegister.Verdict));
    }
}
