using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Encapsulates the proof header, leaf positions, step lengths and domain-separated Fiat-Shamir challenge derivation
/// for the dual-segment Pietrzak tree over <c>[r_0, E]</c> and <c>[E + 1 + r_0, 2E + 1]</c>, whose halving rounds fold
/// <see cref="Repetitions"/> mixed copies of the claim (proof format 3).
/// </summary>
internal readonly struct PietrzakSchedule
{
    /// <summary>
    /// The number of mixed copies <c>rho</c> that every halving round produces, and that the verifier checks one by one
    /// at the end. A forgery through an element whose order <c>q</c> has no prime factor up to
    /// <see cref="HalfOrderSmoothPart.PrimeBound"/> survives one try with probability at most <c>q^-rho</c>.
    /// </summary>
    public const int Repetitions = 3;

    private static ReadOnlySpan<byte> RoundDomainTag => "gsharp-prp-round-v3"u8;

    public PietrzakSchedule(FermatPrpProofHeader header)
    {
        Header = header;
        SegmentLeafCount = 1 << header.ProofPower;
        StepSize = header.E >> header.ProofPower;
        Remainder = header.E & (SegmentLeafCount - 1);
        SegmentBStart = header.E + 1L + Remainder;
    }

    public FermatPrpProofHeader Header { get; }

    public int E => Header.E;

    public uint Base => Header.Base;

    public int ProofPower => Header.ProofPower;

    public int ResidueWords => Header.ResidueWords;

    public int SegmentLeafCount { get; }

    public int TotalLeafSlots => SegmentLeafCount * 2;

    /// <summary>
    /// Gets the leaf slots <c>2n</c> plus the workspace of the folded copies, <c>rho</c> arrays of <c>n / 2</c> residues
    /// (<c>n = 2^k</c>), which start at <see cref="TotalLeafSlots"/>.
    /// </summary>
    public int TotalStorageSlots => TotalLeafSlots + Repetitions * (SegmentLeafCount / 2);

    /// <summary>Gets the number of witnesses of a proof: two for round 0, then <c>rho</c> for each further round.</summary>
    public int WitnessCount => 2 + Repetitions * (ProofPower - 1);

    /// <summary>Returns the workspace slot of residue <paramref name="index"/> of folded copy <paramref name="copy"/>.</summary>
    public int GetWorkSlot(int copy, int index) => TotalLeafSlots + copy * (SegmentLeafCount / 2) + index;

    public int StepSize { get; }

    public int Remainder { get; }

    public long SegmentBStart { get; }

    public long GetLeafIteration(int leafSlot) =>
        leafSlot < SegmentLeafCount
            ? Remainder + (long)leafSlot * StepSize
            : SegmentBStart + (long)(leafSlot - SegmentLeafCount) * StepSize;

    public bool TryGetLeafSlot(long iteration, out int leafSlot)
    {
        if (iteration >= Remainder && iteration < E)
        {
            var offset = iteration - Remainder;
            if (offset % StepSize == 0)
            {
                leafSlot = (int)(offset / StepSize);
                return true;
            }
        }
        else if (iteration >= SegmentBStart && iteration < 2L * E + 1)
        {
            var offset = iteration - SegmentBStart;
            if (offset % StepSize == 0)
            {
                leafSlot = SegmentLeafCount + (int)(offset / StepSize);
                return true;
            }
        }

        leafSlot = -1;
        return false;
    }

    public long NextLeafAfter(long iteration)
    {
        if (iteration < Remainder)
        {
            return Remainder;
        }

        var lastLeafA = E - (long)StepSize;
        if (iteration < lastLeafA)
        {
            var nextIndex = (iteration - Remainder) / StepSize + 1;
            return Remainder + nextIndex * StepSize;
        }

        if (iteration < SegmentBStart)
        {
            return SegmentBStart;
        }

        var lastLeafB = 2L * E + 1 - StepSize;
        if (iteration < lastLeafB)
        {
            var nextIndex = (iteration - SegmentBStart) / StepSize + 1;
            return SegmentBStart + nextIndex * StepSize;
        }

        return long.MaxValue;
    }

    /// <summary>
    /// Derives the <c>rho x m</c> challenges of a halving round that folds <c>m</c> claims <c>(X_j, Y_j)</c> with their
    /// witnesses <c>mu_j</c>: <c>D = SHA256(tag || header || round || X || Y || mu)</c> and
    /// <c>c[i][j] = LE64(SHA256(D || i || j)[0..8]) | 2^63</c>, written to <c>challenges[i * m + j]</c>.
    /// </summary>
    /// <remarks>
    /// Every row depends on the claims and witnesses of all columns, and the top bit is set so that the exponentiation
    /// of the folding takes a fixed 63 squarings. The low bit is left as the hash gives it: the elements of odd order
    /// that the mixing is built against do not care, and the sign <c>-1</c> never reaches a challenge because the
    /// residues are in the signed form.
    /// </remarks>
    public void DeriveRoundChallenges(
        int round,
        ReadOnlySpan<uint[]> xs,
        ReadOnlySpan<uint[]> ys,
        ReadOnlySpan<uint[]> witnesses,
        Span<ulong> challenges)
    {
        var m = xs.Length;
        if (ys.Length != m || witnesses.Length != m || challenges.Length != Repetitions * m)
        {
            throw new ArgumentException("The claims, witnesses and challenges of a round must agree in count.");
        }

        Span<byte> meta = stackalloc byte[24];
        WriteHeaderBytes(meta[..16]);
        BinaryPrimitives.WriteInt32LittleEndian(meta[16..20], Repetitions);
        BinaryPrimitives.WriteInt32LittleEndian(meta[20..24], round);

        Span<byte> seed = stackalloc byte[32 + 8];
        using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            sha.AppendData(RoundDomainTag);
            sha.AppendData(meta);
            AppendAll(sha, xs);
            AppendAll(sha, ys);
            AppendAll(sha, witnesses);
            sha.GetHashAndReset(seed[..32]);
        }

        Span<byte> digest = stackalloc byte[32];
        for (var i = 0; i < Repetitions; i++)
        {
            for (var j = 0; j < m; j++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(seed[32..36], i);
                BinaryPrimitives.WriteInt32LittleEndian(seed[36..40], j);
                SHA256.HashData(seed, digest);
                challenges[i * m + j] = BinaryPrimitives.ReadUInt64LittleEndian(digest[..8]) | (1UL << 63);
            }
        }
    }

    private static void AppendAll(IncrementalHash sha, ReadOnlySpan<uint[]> values)
    {
        foreach (var value in values)
        {
            sha.AppendData(MemoryMarshal.AsBytes(value.AsSpan()));
        }
    }

    private void WriteHeaderBytes(Span<byte> destination)
    {
        BinaryPrimitives.WriteInt32LittleEndian(destination[..4], Header.E);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..8], Header.Base);
        BinaryPrimitives.WriteInt32LittleEndian(destination[8..12], Header.ProofPower);
        BinaryPrimitives.WriteInt32LittleEndian(destination[12..16], Header.ResidueWords);
    }
}
