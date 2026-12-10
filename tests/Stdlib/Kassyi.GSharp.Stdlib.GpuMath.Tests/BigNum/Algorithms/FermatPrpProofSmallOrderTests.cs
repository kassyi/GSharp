#nullable enable

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

using static FermatTestMath;

/// <summary>
/// Tests of the order rule of <see cref="FermatAlgorithm.VerifyProof"/>: a composite verdict is refused when the claimed
/// <c>a^(N-1)</c> could be off by an element whose order has no prime factor above <c>2^24</c>.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-forgery-rejected</b>: proofs of a prime <c>N</c> that claim a wrong <c>u_K</c> and still pass
/// every halving check (built by the prover of <c>reference/v2ref.py</c> with an element of order 5 or 25) are
/// <c>IsValid == false</c> with a reason that names the order, not the final check, and never a composite verdict. The
/// truth of each vector, <c>a^(N-1) = 1 (mod N)</c>, is computed in the test.</description></item>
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
    // Forgeries of #1412 through an element of order 5 (E = 3, 11, 31; base 3): u_K is |h^j * u_K| for h of order 5 and
    // mu_0 is multiplied by a power of h until the challenges cancel the error. Main reported each as a valid composite.
    public static TheoryData<int, uint, int, string, string, string[]> OrderFiveForgeries =>
        new()
        {
            { 3, 3u, 1, "11", "35", ["21"] },
            { 11, 3u, 1, "3855657", "1439034", ["285617"] },
            {
                31, 3u, 2, "967433634623603932", "398960303150291652",
                ["1614139647610467143", "1405961251146031533"]
            },
        };

    public static TheoryData<int, uint, int> HonestCompositeCases =>
        new()
        {
            { 29, 3u, 2 },
            { 41, 3u, 3 },
            { 63, 3u, 3 },
            { 95, 3u, 4 },
        };

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(OrderFiveForgeries))]
    public void VerifyProof_ForgedThroughElementOfOrderFive_IsRejected(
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

        // N is prime and a^(N-1) = 1, so a composite verdict is wrong; the forgery reaches the verdict because the halving
        // checks pass, so only the order rule can refuse it.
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
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:Compute `power = next;` -> `break;` (L = 65)
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:IsOrderRuleViolated `return verdictPower.AsSpan().SequenceEqual(endpointPower);` -> `return false;`
        const int E = 87;
        using var context = Enter(E);
        var n = ModulusOf(E);
        var proof = BuildProof(
            E,
            3,
            1,
            "2240018925527359631658858082317084879189012955705651",
            "12268387882830164292800364372436218412588805282382043",
            ["18071197083926206481655754127849232226281658538686967"]);

        Assert.True(BigInteger.ModPow(3, n - 1, n).IsOne, "The vector is not for a prime modulus.");
        var verification = FermatAlgorithm.VerifyProof(proof);

        Assert.Equal(new BigInteger(325), HalfOrderSmoothPart.Of(E));
        AssertRefusedByOrderRule(verification);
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
        Assert.Equal(ExpectedSquarings(e, proofPower, isComposite: true), verification.Squarings);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void VerifyProof_HonestProofsAcrossHostExponentsAndBases_AreNeverRefused()
    {
        // Property: an honest proof is valid, with the verdict of the reference, for every host exponent (2..31), four bases
        // and the smallest and the deepest tree, so the order rule never refuses a proof that it should certify.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakProofVerifier.cs:IsOrderRuleViolated `return verdictPower.AsSpan().SequenceEqual(endpointPower);` -> `return !verdictPower.AsSpan().SequenceEqual(endpointPower);`
        // input: every composite N(E) with L > 1 in the sweep (L = 1 skips the rule, e.g. E = 21)
        var composites = 0;
        var compositesWithRule = 0;
        var primes = 0;
        for (var e = 2; e <= 31; e++)
        {
            var deepest = (int)Math.Floor(Math.Log2(e));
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

                    var verification = FermatAlgorithm.VerifyProof(runner.LastProof);

                    var label = $"E = {e}, base {@base}, k = {proofPower}";
                    Assert.True(verification.IsValid, $"{label}: {verification.FailureReason}");
                    Assert.Equal(expected, verification.IsProbablePrime);
                    Assert.Equal(ExpectedSquarings(e, proofPower, isComposite: !expected), verification.Squarings);
                    if (expected)
                    {
                        primes++;
                    }
                    else
                    {
                        composites++;
                        if (SmoothPartOfHalfOrder(e) > 1)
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

        // The halving checks passed; the order rule is what refuses.
        Assert.Contains("order", verification.FailureReason);
        Assert.DoesNotContain("Final Pietrzak check", verification.FailureReason);
    }

    // Squarings of a verification: 2 * r_0 + 1 + d + 254 * (k + 1), and 2 * (bitLength(L) - 1) more for a composite verdict.
    private static long ExpectedSquarings(int e, int proofPower, bool isComposite)
    {
        var leafCount = 1 << proofPower;
        var stepSize = e / leafCount;
        var remainder = e - leafCount * stepSize;
        var orderRule = isComposite ? 2 * ((long)SmoothPartOfHalfOrder(e).GetBitLength() - 1) : 0;
        return (2L * remainder) + 1 + stepSize + (254L * (proofPower + 1)) + orderRule;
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
