#nullable enable

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

using static FermatTestMath;

/// <summary>
/// Tests that the proofs of <see cref="FermatAlgorithm"/> are, value for value, the proofs of the format definition: the
/// vectors below come from a Python model of proof format 3 (three mixed copies, 64-bit challenges) and a
/// <see cref="BigInteger"/> prover written in the tests from the same definition.
/// </summary>
/// <remarks>
/// <para>
/// A prover and a verifier that call the same folding and challenge code stay consistent when that code is wrong, so
/// completeness tests cannot see a change of the hash input, of the mixing or of the copy order. These vectors can.
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-reference-proof</b>: the proof of a run, <c>u_E</c>, <c>u_K</c> and every witness, equals the
/// Python vector, for the host and the GPU stage, <c>r_0 = 0</c> and <c>r_0 &gt; 0</c>, one round and several
/// rounds.</description></item>
/// <item><description><b>P-reference-prover</b>: the test-side <see cref="PietrzakReferenceProver"/> yields the same
/// vector, so the forgeries built with it elsewhere follow the format.</description></item>
/// <item><description><b>P-challenges</b>: <see cref="PietrzakSchedule.DeriveRoundChallenges"/> equals the challenges of the
/// reference prover for round 0 and for a later round, byte for byte.</description></item>
/// </list>
/// </para>
/// </remarks>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class FermatPrpProofReferenceVectorTests
{
    // E = 5 (k = 1: only round 0), 11 (r_0 = 3 and 3 rounds), 31 (host stage, 2 rounds), 41 (GPU stage, 3 rounds, composite).
    // Witnesses in the order of the proof: the two of round 0, then three for each later round.
    public static TheoryData<int, uint, int, string, string, string[]> HonestVectors =>
        new()
        {
            { 5, 3u, 1, "445", "326", ["480", "711"] },
            {
                11, 3u, 3, "3855657", "2268395",
                ["364807", "3599133", "2944703", "124159", "3116790", "324841", "2791771", "782719"]
            },
            {
                31, 3u, 2, "967433634623603932", "2793003823709727767",
                [
                    "2872970738824151905", "807664337578699759", "2690777845516840365", "1197355928852285788",
                    "531730540013857886",
                ]
            },
            {
                41, 3u, 3, "752750807829120630088151", "1672925341057185659252593",
                [
                    "734741380034163949115401", "2652591482877627301942192", "3784725656186889715295406",
                    "1611761952321277363957071", "3063679143054540532556965", "2233234428803912043014535",
                    "2558221973009074311877732", "985964331766022444198004",
                ]
            },
        };

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(HonestVectors))]
    public void Run_KnownExponents_EmitsTheReferenceProof(
        int e,
        uint @base,
        int proofPower,
        string residueE,
        string residueK,
        string[] witnesses)
    {
        using var context = Enter(e);
        using var runner = new FermatAlgorithm(e, @base, new FermatPrpOptions { ProofPower = proofPower });

        runner.Run();
        var proof = runner.LastProof;

        // A different order or content of the hashed values, a different mixing of the copies or a different copy order changes
        // the challenges and with them every later witness.
        // mutant: PietrzakArithmetic.cs FoldClaims `var left = witnesses[i % m];` -> `var left = witnesses[(i + 1) % m];`
        // mutant: PietrzakSchedule.cs DeriveRoundChallenges `challenges[i * m + j] = ...` -> `challenges[i * m + j] = j == i % m ? (...) : 1UL << 63` (diagonal mixing)
        // mutant: PietrzakSchedule.cs DeriveRoundChallenges `AppendAll(sha, ys);` removed
        Assert.NotNull(proof);
        Assert.Equal(BigInteger.Parse(residueE), FromWords(proof.ResidueE.Span));
        Assert.Equal(BigInteger.Parse(residueK), FromWords(proof.ResidueK.Span));
        Assert.Equal(witnesses.Length, proof.Witnesses.Count);
        for (var t = 0; t < witnesses.Length; t++)
        {
            Assert.Equal(BigInteger.Parse(witnesses[t]), FromWords(proof.Witnesses[t].Span));
        }

        var verification = FermatAlgorithm.VerifyProof(proof);
        Assert.True(verification.IsValid, verification.FailureReason);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(HonestVectors))]
    public void Prove_ReferenceProverOfTheTests_EmitsTheReferenceProof(
        int e,
        uint @base,
        int proofPower,
        string residueE,
        string residueK,
        string[] witnesses)
    {
        var result = PietrzakReferenceProver.Prove(e, @base, proofPower);

        Assert.Equal(BigInteger.Parse(residueE), result.ResidueE);
        Assert.Equal(BigInteger.Parse(residueK), result.ResidueK);
        Assert.Equal(witnesses.Select(BigInteger.Parse), result.Witnesses);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(31, 2, 0)]
    [InlineData(31, 2, 1)]
    [InlineData(41, 3, 2)]
    public void DeriveRoundChallenges_AgainstTheReferenceHashing_AreEqual(int e, int proofPower, int round)
    {
        // The values hashed are fixed numbers: any residues will do, so the checks sees the hash input only. Round 0 folds
        // two claims, a later round three.
        var header = new FermatPrpProofHeader(e, 3, proofPower);
        var schedule = new PietrzakSchedule(header);
        var n = ModulusOf(e);
        var m = round == 0 ? 2 : PietrzakSchedule.Repetitions;
        var random = new Random(1412 + e + round);
        BigInteger[] Residues() => [.. Enumerable.Range(0, m).Select(_ => RandomBelow(random, n / 2) + 1)];
        var xs = Residues();
        var ys = Residues();
        var mus = Residues();
        var expected = PietrzakReferenceProver.Challenges(e, 3, proofPower, header.ResidueWords, round, xs, ys, mus);
        var actual = new ulong[PietrzakSchedule.Repetitions * m];

        schedule.DeriveRoundChallenges(
            round,
            ToWordArrays(xs, header.ResidueWords),
            ToWordArrays(ys, header.ResidueWords),
            ToWordArrays(mus, header.ResidueWords),
            actual);

        // mutant: PietrzakSchedule.cs DeriveRoundChallenges `BinaryPrimitives.WriteInt32LittleEndian(seed[36..40], j);` -> `(seed[36..40], 0)`
        // mutant: PietrzakSchedule.cs DeriveRoundChallenges `| (1UL << 63)` removed
        for (var i = 0; i < PietrzakSchedule.Repetitions; i++)
        {
            for (var j = 0; j < m; j++)
            {
                Assert.Equal(expected[i][j], actual[i * m + j]);
                Assert.True(actual[i * m + j] >= 1UL << 63, "The top bit of a challenge is not set.");
            }
        }
    }

    private static uint[][] ToWordArrays(BigInteger[] values, int words) =>
        [.. values.Select(value => ToWords(value, words))];

    private static IDisposable? Enter(int e)
    {
        if (e <= 31)
        {
            return null;
        }

        CudaCapability.EnsureGpuAvailable();
        return new GpuKernelLoader.CudaContextScope();
    }
}
