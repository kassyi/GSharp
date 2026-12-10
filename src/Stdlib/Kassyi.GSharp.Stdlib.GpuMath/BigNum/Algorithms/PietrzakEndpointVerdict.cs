namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>Holds the Fermat probable-prime congruence outcome computed on verified endpoints.</summary>
/// <param name="IsProbablePrime">Whether <c>|u_K * a^10| == u_E</c>.</param>
/// <param name="Residue64">The low 64 bits of <c>|u_K * a^10|</c>.</param>
/// <param name="CheckResidue64">The low 64 bits of <c>u_E</c>.</param>
/// <param name="Residue"><c>|u_K * a^10|</c> in full, for the order rule of <see cref="PietrzakProofVerifier"/>.</param>
internal readonly record struct PietrzakEndpointVerdict(
    bool IsProbablePrime,
    ulong Residue64,
    ulong CheckResidue64,
    uint[] Residue);
