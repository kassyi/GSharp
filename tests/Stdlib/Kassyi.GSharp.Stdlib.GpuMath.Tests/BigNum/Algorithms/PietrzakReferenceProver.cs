#nullable enable

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

using static FermatTestMath;

/// <summary>
/// A <see cref="BigInteger"/> prover of the Pietrzak proof format 3, written from the format definition and sharing no
/// code with <see cref="PietrzakSchedule"/>, <see cref="PietrzakArithmetic"/> or <see cref="PietrzakProverSession"/>:
/// the challenge hashing, the mixing of the three copies and the halving of the claims are done directly with
/// <see cref="SHA256"/> and <see cref="BigInteger.ModPow(BigInteger, BigInteger, BigInteger)"/>.
/// </summary>
/// <remarks>
/// Symbols: <c>n = 2^k</c> leaves per segment, <c>d = floor(E / 2^k)</c>, <c>r_0 = E mod 2^k</c>. Round 0 folds the claims
/// <c>(a_0, u_E)</c> and <c>(b_0, u_K)</c> into three copies; later rounds fold the three copies into three.
/// </remarks>
internal static class PietrzakReferenceProver
{
    public const int Copies = 3;

    /// <summary>The proof's values in the order of <see cref="FermatPrpProof.Witnesses"/>, with the stated <c>u_E</c>, <c>u_K</c>.</summary>
    public sealed record Result(BigInteger ResidueE, BigInteger ResidueK, IReadOnlyList<BigInteger> Witnesses)
    {
        public FermatPrpProof ToProof(int e, uint @base, int proofPower)
        {
            var words = (2 * e + 1 + 31) / 32;
            return new FermatPrpProof(
                new FermatPrpProofHeader(e, @base, proofPower, words),
                ToWords(ResidueE, words),
                ToWords(ResidueK, words),
                [.. Witnesses.Select(w => (ReadOnlyMemory<uint>)ToWords(w, words))]);
        }
    }

    /// <summary>
    /// Builds the honest proof of <c>N(E)</c> to <paramref name="base"/> with <paramref name="proofPower"/> rounds. The
    /// values are in the signed form unless an encoder says otherwise; an encoder changes only the value that is stated
    /// and hashed, never the element it stands for.
    /// </summary>
    /// <param name="e">The exponent <c>E</c> of <c>N = 2^(2E+1) - 2^E + 11</c>.</param>
    /// <param name="base">The base <c>a</c>.</param>
    /// <param name="proofPower">The number of rounds <c>k</c>.</param>
    /// <param name="encodeResidueK">Maps <c>|u_K|</c> to the stated <c>u_K</c> (default: unchanged).</param>
    /// <param name="encodeWitness">Maps (round, index in the round, <c>|mu|</c>) to the stated witness (default: unchanged).</param>
    public static Result Prove(
        int e,
        uint @base,
        int proofPower,
        Func<BigInteger, BigInteger>? encodeResidueK = null,
        Func<int, int, BigInteger, BigInteger>? encodeWitness = null)
    {
        var n = ModulusOf(e);
        var leafCount = 1 << proofPower;
        var stepSize = e >> proofPower;
        var remainder = e & (leafCount - 1);
        var words = (2 * e + 1 + 31) / 32;

        var segmentA = new BigInteger[leafCount];
        var segmentB = new BigInteger[leafCount];
        for (var j = 0; j < leafCount; j++)
        {
            segmentA[j] = BigInteger.ModPow(@base, BigInteger.One << (remainder + j * stepSize), n);
            segmentB[j] = BigInteger.ModPow(@base, BigInteger.One << (e + 1 + remainder + j * stepSize), n);
        }

        var residueE = Signed(BigInteger.ModPow(@base, BigInteger.One << e, n), n);
        var residueK = Signed(BigInteger.ModPow(@base, BigInteger.One << (2 * e + 1), n), n);
        var statedK = encodeResidueK?.Invoke(residueK) ?? residueK;

        BigInteger[][] arrays = [segmentA, segmentB];
        BigInteger[] xs = [Signed(segmentA[0], n), Signed(segmentB[0], n)];
        BigInteger[] ys = [residueE, residueK];
        BigInteger[] statedYs = [residueE, statedK];
        var witnesses = new List<BigInteger>();

        for (var round = 0; round < proofPower; round++)
        {
            var m = arrays.Length;
            var half = arrays[0].Length / 2;
            var mus = new BigInteger[m];
            var statedMus = new BigInteger[m];
            for (var l = 0; l < m; l++)
            {
                mus[l] = Signed(arrays[l][half], n);
                statedMus[l] = encodeWitness?.Invoke(round, l, mus[l]) ?? mus[l];
                witnesses.Add(statedMus[l]);
            }

            var challenges = Challenges(e, @base, proofPower, words, round, xs, statedYs, statedMus);
            var next = new BigInteger[Copies][];
            for (var i = 0; i < Copies; i++)
            {
                next[i] = new BigInteger[half];
                for (var j = 0; j < half; j++)
                {
                    var value = arrays[i % m][j + half];
                    for (var l = 0; l < m; l++)
                    {
                        value = value * BigInteger.ModPow(arrays[l][j], challenges[i][l], n) % n;
                    }

                    next[i][j] = value;
                }
            }

            arrays = next;
            (xs, ys) = Fold(n, xs, ys, mus, challenges);
            statedYs = ys;
        }

        return new Result(residueE, statedK, witnesses);
    }

    /// <summary>
    /// Returns the <c>3 x m</c> challenges of a round: <c>D = SHA256(tag || E || base || k || words || 3 || round || X ||
    /// Y || mu)</c>, then <c>c[i][j] = LE64(SHA256(D || i || j)[0..8]) | 2^63</c>, every number a little-endian 32-bit
    /// integer and every residue <paramref name="words"/> little-endian 32-bit words.
    /// </summary>
    public static ulong[][] Challenges(
        int e,
        uint @base,
        int proofPower,
        int words,
        int round,
        BigInteger[] xs,
        BigInteger[] ys,
        BigInteger[] mus)
    {
        var input = new List<byte>();
        input.AddRange("gsharp-prp-round-v3"u8.ToArray());
        foreach (var number in new[] { e, unchecked((int)@base), proofPower, words, Copies, round })
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, number);
            input.AddRange(bytes);
        }

        foreach (var residue in xs.Concat(ys).Concat(mus))
        {
            var residueWords = ToWords(residue, words);
            for (var w = 0; w < words; w++)
            {
                var bytes = new byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(bytes, residueWords[w]);
                input.AddRange(bytes);
            }
        }

        var seed = SHA256.HashData([.. input]);
        var m = xs.Length;
        var result = new ulong[Copies][];
        for (var i = 0; i < Copies; i++)
        {
            result[i] = new ulong[m];
            for (var j = 0; j < m; j++)
            {
                var block = new byte[40];
                seed.CopyTo(block, 0);
                BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(32), i);
                BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(36), j);
                result[i][j] = BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(block)) | (1UL << 63);
            }
        }

        return result;
    }

    /// <summary>
    /// Folds <c>m</c> claims and their witnesses into three: copy <c>i</c> is
    /// <c>(|mu_(i mod m) * prod_j X_j^c[i][j]|, |Y_(i mod m) * prod_j mu_j^c[i][j]|)</c>.
    /// </summary>
    public static (BigInteger[] Xs, BigInteger[] Ys) Fold(
        BigInteger n,
        BigInteger[] xs,
        BigInteger[] ys,
        BigInteger[] mus,
        ulong[][] challenges)
    {
        var m = xs.Length;
        var nextXs = new BigInteger[Copies];
        var nextYs = new BigInteger[Copies];
        for (var i = 0; i < Copies; i++)
        {
            var x = mus[i % m];
            var y = ys[i % m];
            for (var j = 0; j < m; j++)
            {
                x = x * BigInteger.ModPow(xs[j], challenges[i][j], n) % n;
                y = y * BigInteger.ModPow(mus[j], challenges[i][j], n) % n;
            }

            nextXs[i] = Signed(x, n);
            nextYs[i] = Signed(y, n);
        }

        return (nextXs, nextYs);
    }
}
