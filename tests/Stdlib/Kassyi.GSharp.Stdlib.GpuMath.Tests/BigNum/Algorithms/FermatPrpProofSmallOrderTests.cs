#nullable enable

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

using static FermatTestMath;

/// <summary>
/// Tests of the two parts of <see cref="FermatAlgorithm.VerifyProof"/> that refuse a forgery of a prime <c>N</c> built
/// from an element of small odd order: the order rule (a composite verdict whose claimed <c>a^(N-1)</c> has an order that
/// divides <c>L</c>, the part of <c>(N - 1) / 2</c> made of primes up to <c>2^28</c>, is refused) and the three mixed
/// copies of the proof, each of which has to pass its own final check.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-forgery-rejected</b>: proofs of a prime <c>N</c> that claim a wrong <c>u_K</c> and pass every
/// final check of the three copies (found by drawing the challenges again, with a Python model of the format) are
/// <c>IsValid == false</c> with a reason that names the order, not a final check, and never a composite verdict. The truth
/// of each vector, <c>a^(N-1) = 1 (mod N)</c>, is computed in the test.</description></item>
/// <item><description><b>P-every-copy-counts</b>: a forgery that passes the first two copies and fails the third is
/// refused by the third, and for the 100 forgeries of one family through an element of order 5 the copy that fails first is
/// the one the Python model predicts (so a verifier that mixes the copies less than the format says, or checks fewer,
/// is caught).</description></item>
/// <item><description><b>P-honest-certified</b>: honest proofs of a composite <c>N</c> stay valid with
/// <c>IsProbablePrime == false</c>, in the squarings of a prime <c>N</c> plus <c>2 * (bitLength(L) - 1)</c>, for every host
/// exponent and four bases, and for GPU-stage composites.</description></item>
/// </list>
/// </para>
/// </remarks>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class FermatPrpProofSmallOrderTests
{
    // The sweep verifies with this bound of the order rule instead of 2^28, so that the trial division over the primes stays
    // short for the many exponents it covers; the public bound is checked by the cases below it.
    private const int SweepBound = 1 << 16;

    // The first draw of each of these forgeries of a prime N (E = 3, 31, 51; base 3) that passes every final check, from a
    // Python model of the format: u_E is the honest one, u_K is |h^j * u_K| for h of order 5 (E = 3, 31) or 13 (E = 51), the
    // round 0 witnesses are multiplied by powers of h, and the later witnesses are honest for the forged claims. Without the
    // order rule each is accepted as a composite.
    public static TheoryData<int, uint, int, string, string, string[]> ForgeriesPassingEveryCopy =>
        new()
        {
            { 3, 3u, 1, "11", "35", ["30", "26"] },
            {
                31, 3u, 2, "1714764079147554214", "3105452583832514058",
                [
                    "1252461595431465899", "1298246770457647587", "1730101299144441758", "972122902436853608",
                    "3039231570208607832",
                ]
            },
            {
                51, 3u, 4, "123225652872129505612085742899", "253601894437044900198651361546",
                [
                    "3317215985356848373471686321495", "1429505443489233473460325867775",
                    "4721373001094338516003970437091", "4796080510149469444621702600755",
                    "992283361092500798280600148936", "3666963200308519587292433423391",
                    "5053624864578822073852058880882", "97675061705606829193587076197",
                    "193497213948671177360126515428", "4314255918407954633891155161677",
                    "2420919218984176457956111440550",
                ]
            },
        };

    // E = 27 is here because L(27) has the prime factor 237815803, between 2^26 and 2^28: only a verifier that divides up to the
    // public bound 2^28 reaches the squarings and the refusal text expected below.
    public static TheoryData<int, uint, int> HonestCompositeCases =>
        new()
        {
            { 27, 3u, 3 },
            { 29, 3u, 2 },
            { 41, 3u, 3 },
            { 63, 3u, 3 },
            { 95, 3u, 4 },
        };

    // For E = 3, base 3, k = 1, h = g^((N - 1) / 5) of order 5 for the first g >= 2 with |h| != 1, and the forgery
    // (u_E, |h^j * u_K|, [|h^sA * mu_A|, |h^sB * mu_B|]) at index 25 * (j - 1) + 5 * sA + sB for j = 1..4, sA, sB = 0..4: the
    // first copy whose final check fails in the Python model ('0', '1', '2'), or 'A' when the three copies pass.
    private const string FirstFailingCopyOfOrderFiveFamily =
        "100111A000010000011000000100010000101110110010110010000010000001000000001001010000002000020000000100";

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(ForgeriesPassingEveryCopy))]
    public void VerifyProof_ForgedThroughElementOfSmallOrderPassingEveryCopy_IsRejectedByTheOrderRule(
        int e,
        uint @base,
        int proofPower,
        string residueE,
        string residueK,
        string[] witnesses)
    {
        using var context = Enter(e);
        var n = ModulusOf(e);
        var proof = BuildProof(e, @base, proofPower, residueE, residueK, witnesses);

        // N is prime and a^(N-1) = 1, so a composite verdict is wrong; the forgery reaches the verdict because all three
        // final checks pass, so only the order rule can refuse it.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:IsOrderRuleViolated `return verdictPower.AsSpan().SequenceEqual(endpointPower);` -> `return false;`
        Assert.True(BigInteger.ModPow(@base, n - 1, n).IsOne, "The vector is not for a prime modulus.");
        var verification = FermatAlgorithm.VerifyProof(proof);

        AssertRefusedByOrderRule(verification);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void VerifyProof_ForgedThroughElementOfOrderTwentyFiveOnPrimeModulus_IsRejected()
    {
        // E = 87: N is prime, 25 divides (N - 1) / 2 and L = 325 = 5^2 * 13. The forgery claims u_E * h^i and u_K * h^j with
        // h of order 25 and j - i a unit mod 5, so the claimed a^(N-1) has order 25 and is only removed by L, not by 65.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:SmoothPartVisitor.Visit `Result *= power;` -> `Result *= prime;` (L = 65)
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:IsOrderRuleViolated `return verdictPower.AsSpan().SequenceEqual(endpointPower);` -> `return false;`
        const int E = 87;
        using var context = Enter(E);
        var n = ModulusOf(E);
        var proof = BuildProof(
            E,
            3,
            1,
            "22646639279342617725166768655142177845711304058050030",
            "23381133818426800740753745416679016440580907553868972",
            [
                "15334315176865396570982708907459171701186217412845170",
                "22997821232562401331593086180224131443653368065482206",
            ]);

        Assert.True(BigInteger.ModPow(3, n - 1, n).IsOne, "The vector is not for a prime modulus.");
        var verification = FermatAlgorithm.VerifyProof(proof);

        Assert.Equal(new BigInteger(325), HalfOrderSmoothPart.Of(E));
        AssertRefusedByOrderRule(verification);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void VerifyProof_ForgeryPassingTheFirstTwoCopiesOnly_IsRejectedByTheThirdCopy()
    {
        // E = 3, base 3, k = 1: u_K = 39 and the witnesses [30, 14] pass the final check of copies 0 and 1 and fail copy 2
        // (Python model, drawn among the forgeries through elements of order 5 and 13). The order rule would not refuse
        // it either: it fails before a verdict is reached.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:Verify `copy < xs.Length` -> `copy < xs.Length - 1`
        var proof = BuildProof(3, 3, 1, "11", "39", ["30", "14"]);

        var verification = FermatAlgorithm.VerifyProof(proof);

        Assert.False(verification.IsValid);
        Assert.False(verification.IsProbablePrime);
        Assert.NotNull(verification.FailureReason);
        Assert.Contains("failed for copy 2", verification.FailureReason);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void VerifyProof_FamilyOfOrderFiveForgeries_FailsOnTheCopyThePythonModelPredicts()
    {
        // 100 forgeries of N(3) through h of order 5, verified with a bound below 5 so that the order rule is off: the
        // copy that fails (or acceptance, for the one draw that passes all three) is the model's. A mixing that uses fewer
        // challenges per row, a row that does not depend on every column or a different hash order changes the failing copy of
        // many of them.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakArithmetic.cs:FoldClaims `left = MulPow64(xs[j], challenge, left);` -> `left = MulPow64(xs[j], j == i % m ? challenge : 1UL << 63, left);` (diagonal mixing)
        const int E = 3;
        var n = ModulusOf(E);
        var generator = 2;
        BigInteger h;
        while (Signed(h = BigInteger.ModPow(generator, (n - 1) / 5, n), n).IsOne)
        {
            generator++;
        }

        var honest = PietrzakReferenceProver.Prove(E, 3, 1);
        var words = (2 * E + 1 + 31) / 32;
        var observed = new System.Text.StringBuilder();
        for (var j = 1; j <= 4; j++)
        {
            for (var sA = 0; sA < 5; sA++)
            {
                for (var sB = 0; sB < 5; sB++)
                {
                    var forged = new FermatPrpProof(
                        new FermatPrpProofHeader(E, 3, 1, words),
                        ToWords(honest.ResidueE, words),
                        ToWords(Signed(honest.ResidueK * BigInteger.ModPow(h, j, n) % n, n), words),
                        [
                            ToWords(Signed(honest.Witnesses[0] * BigInteger.ModPow(h, sA, n) % n, n), words),
                            ToWords(Signed(honest.Witnesses[1] * BigInteger.ModPow(h, sB, n) % n, n), words),
                        ]);

                    var verification = PietrzakProofVerifier.Verify(forged, primeBound: 4);

                    observed.Append(verification.IsValid ? 'A' : verification.FailureReason is { } reason ? reason[^2] : '?');
                }
            }
        }

        Assert.Equal(FirstFailingCopyOfOrderFiveFamily, observed.ToString());
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(HonestCompositeCases))]
    public void VerifyProof_HonestCompositeProof_IsStillCertified(int e, uint @base, int proofPower)
    {
        using var context = Enter(e);
        using var runner = new FermatAlgorithm(e, @base, new FermatPrpOptions { ProofPower = proofPower });
        runner.Run();
        var proof = runner.LastProof;
        Assert.NotNull(proof);
        var smoothPart = SmoothPartOfHalfOrder(e);

        var verification = FermatAlgorithm.VerifyProof(proof);

        // The composite verdict stays valid; L > 1 makes the order rule run (so that the rows of the rule are not skipped).
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:IsOrderRuleViolated `return verdictPower.AsSpan().SequenceEqual(endpointPower);` -> `return !verdictPower.AsSpan().SequenceEqual(endpointPower);`
        Assert.False(PrpReference(e, @base).IsProbablePrime);
        Assert.True(smoothPart > 1, "The order rule is not exercised.");
        Assert.True(verification.IsValid, verification.FailureReason);
        Assert.False(verification.IsProbablePrime);
        Assert.Equal(ExpectedSquarings(proofPower, e, smoothPart, isComposite: true), verification.Squarings);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void VerifyProof_HonestProofsAcrossHostExponentsAndBases_AreNeverRefused()
    {
        // Property: an honest proof is valid, with the verdict of the reference, for every host exponent (2..31), four bases
        // and the smallest and the deepest tree, so the order rule never refuses a proof that it should certify.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:IsOrderRuleViolated `return verdictPower.AsSpan().SequenceEqual(endpointPower);` -> `return !verdictPower.AsSpan().SequenceEqual(endpointPower);`
        // input: every composite N(E) with L > 1 in the sweep (L = 1 skips the rule, e.g. E = 21 at the sweep bound)
        var composites = 0;
        var compositesWithRule = 0;
        var primes = 0;
        for (var e = 2; e <= 31; e++)
        {
            var deepest = (int)Math.Floor(Math.Log2(e));
            var smoothPart = SmoothPartOfHalfOrder(e, SweepBound);
            foreach (var @base in new uint[] { 2, 3, 5, 7 })
            {
                foreach (var proofPower in new[] { 1, deepest }.Distinct())
                {
                    using var runner = new FermatAlgorithm(e, @base, new FermatPrpOptions { ProofPower = proofPower });
                    var result = runner.Run();
                    if (result.SmallDivisor is not null)
                    {
                        Assert.Null(runner.LastProof);
                        continue;
                    }

                    Assert.NotNull(runner.LastProof);
                    var expected = PrpReference(e, @base).IsProbablePrime;

                    var verification = PietrzakProofVerifier.Verify(runner.LastProof, SweepBound);

                    var label = $"E = {e}, base {@base}, k = {proofPower}";
                    Assert.True(verification.IsValid, $"{label}: {verification.FailureReason}");
                    Assert.Equal(expected, verification.IsProbablePrime);
                    Assert.Equal(ExpectedSquarings(proofPower, e, smoothPart, isComposite: !expected), verification.Squarings);
                    if (expected)
                    {
                        primes++;
                    }
                    else
                    {
                        composites++;
                        if (smoothPart > 1)
                        {
                            compositesWithRule++;
                        }
                    }
                }
            }
        }

        // Coverage witness: the sweep reaches prime N (the rule is skipped) and composite N with L > 1 (the rule runs).
        Assert.True(primes >= 4, $"Only {primes} prime-modulus proofs were checked.");
        Assert.True(composites >= 100, $"Only {composites} composite-modulus proofs were checked.");
        Assert.True(compositesWithRule >= 50, $"The order rule ran in only {compositesWithRule} proofs.");
    }

    private static void AssertRefusedByOrderRule(FermatPrpVerificationResult verification)
    {
        Assert.False(verification.IsValid);
        Assert.False(verification.IsProbablePrime);
        Assert.NotNull(verification.FailureReason);

        // The final checks passed; the order rule is what refuses.
        Assert.Contains("order", verification.FailureReason);
        Assert.DoesNotContain("Final Pietrzak check", verification.FailureReason);

        // The public path divides up to 2^28.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:Verify `HalfOrderSmoothPart.PrimeBound` -> `HalfOrderSmoothPart.PrimeBound >> 2`
        Assert.Contains("primes up to 268435456", verification.FailureReason);
    }

    // Squarings of a verification: 2 * r_0 + 1 + 3 * d + 756 + 1134 * (k - 1), and 2 * (bitLength(L) - 1) more for a composite verdict.
    private static long ExpectedSquarings(int proofPower, int e, BigInteger smoothPart, bool isComposite)
    {
        var leafCount = 1 << proofPower;
        var stepSize = e / leafCount;
        var remainder = e - leafCount * stepSize;
        var orderRule = isComposite ? 2 * ((long)smoothPart.GetBitLength() - 1) : 0;
        return (2L * remainder) + 1 + (3L * stepSize) + 756 + (1134L * (proofPower - 1)) + orderRule;
    }

    private static FermatPrpProof BuildProof(
        int e,
        uint @base,
        int proofPower,
        string residueE,
        string residueK,
        string[] witnesses)
    {
        var words = (2 * e + 1 + 31) / 32;
        var witnessWords = new ReadOnlyMemory<uint>[witnesses.Length];
        for (var i = 0; i < witnesses.Length; i++)
        {
            witnessWords[i] = ToWords(BigInteger.Parse(witnesses[i]), words);
        }

        return new FermatPrpProof(
            new FermatPrpProofHeader(e, @base, proofPower, words),
            ToWords(BigInteger.Parse(residueE), words),
            ToWords(BigInteger.Parse(residueK), words),
            witnessWords);
    }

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
