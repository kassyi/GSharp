#nullable enable

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

using static FermatTestMath;

/// <summary>
/// Tests that the signed form <c>|x| = min(x, N - x)</c> of a Pietrzak proof leaves no second encoding of a proof
/// through the element <c>-1</c> of order 2.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-negation-rejected</b>: a proof that negates <c>u_K</c> and the round 0 witnesses (which keeps
/// every halving check true for a verifier that reads <c>x</c> and <c>-x</c> as different encodings) is
/// rejected.</description></item>
/// <item><description><b>P-negation-collapses</b>: the same forgery written in the signed form is the honest proof,
/// accepted with the reference verdict, so negation cannot change the verdict.</description></item>
/// </list>
/// </para>
/// </remarks>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class FermatPrpProofSignedFormTests
{
    // E = 5 (N = 2027, prime) and k = 1 is the reproduction of the issue; the other cases add deeper trees, where the
    // later witnesses follow the challenges of the forged values, and a composite N.
    public static TheoryData<int, int> ForgeryCases =>
        new()
        {
            { 5, 1 },
            { 29, 2 },
            { 31, 2 },
            { 31, 3 },
        };

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(ForgeryCases))]
    public void VerifyProof_EndpointAndFirstWitnessNegatedTogether_IsRejected(int e, int proofPower)
    {
        var honest = RunHonestProof(e, proofPower);

        var forged = ForgeNegatedEndpoint(honest, signedForm: false);

        // mutant: PietrzakProofVerifier.cs IsNonZeroSignedResidue `&& math.IsSigned(words)` removed (k = 1 is accepted)
        var verification = FermatAlgorithm.VerifyProof(forged);

        Assert.False(verification.IsValid, $"Forged proof accepted at E = {e}, k = {proofPower}.");
        Assert.False(verification.IsProbablePrime);
        Assert.Contains("signed form", verification.FailureReason);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(ForgeryCases))]
    public void VerifyProof_NegatedForgeryInSignedForm_IsTheHonestProofWithTheReferenceVerdict(int e, int proofPower)
    {
        var honest = RunHonestProof(e, proofPower);

        var forged = ForgeNegatedEndpoint(honest, signedForm: true);

        Assert.Equal(FromWords(honest.ResidueK.Span), FromWords(forged.ResidueK.Span));
        Assert.Equal(honest.Witnesses.Count, forged.Witnesses.Count);
        for (var t = 0; t < honest.Witnesses.Count; t++)
        {
            Assert.Equal(FromWords(honest.Witnesses[t].Span), FromWords(forged.Witnesses[t].Span));
        }

        // mutant: PietrzakArithmetic.cs ComputeEndpointVerdict `Abs(...)` removed around ReadCanonical (wrong verdict)
        var verification = FermatAlgorithm.VerifyProof(forged);

        Assert.True(verification.IsValid, verification.FailureReason);
        Assert.Equal(PrpReference(e, 3).IsProbablePrime, verification.IsProbablePrime);
    }

    private static FermatPrpProof RunHonestProof(int e, int proofPower)
    {
        using var runner = new FermatAlgorithm(e, 3, new FermatPrpOptions { ProofPower = proofPower });
        runner.Run();
        var honest = runner.LastProof;
        Assert.NotNull(honest);
        var honestVerification = FermatAlgorithm.VerifyProof(honest);
        Assert.True(honestVerification.IsValid, honestVerification.FailureReason);
        Assert.Equal(PrpReference(e, 3).IsProbablePrime, honestVerification.IsProbablePrime);
        return honest;
    }

    /// <summary>
    /// Forges a proof of <c>-u_K</c>: negates <c>u_K</c> and the two round 0 witnesses, and computes everything else
    /// honestly for the challenges the verifier derives from the stated values (the reference prover hashes what it
    /// states). The classes of <c>Z_N^* / {+-1}</c> do not change, so every final check of a verifier that ignores the
    /// encoding holds. With <paramref name="signedForm"/>, every value sent or hashed is written as <c>|x|</c>, as the
    /// verifier requires.
    /// </summary>
    private static FermatPrpProof ForgeNegatedEndpoint(FermatPrpProof honest, bool signedForm)
    {
        var header = honest.Header;
        var n = ModulusOf(header.E);
        BigInteger Encode(BigInteger value) => signedForm ? Signed(value, n) : value;

        var forged = PietrzakReferenceProver.Prove(
            header.E,
            header.Base,
            header.ProofPower,
            encodeResidueK: residueK => Encode(n - residueK),
            encodeWitness: (round, _, witness) => round == 0 ? Encode(n - witness) : witness);

        return forged.ToProof(header.E, header.Base, header.ProofPower);
    }
}
