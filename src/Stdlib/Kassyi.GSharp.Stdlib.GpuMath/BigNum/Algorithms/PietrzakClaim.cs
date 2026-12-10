namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>Pairs the residues <c>(X, Y)</c> of a Pietrzak claim, such as the endpoints <c>(u_E, u_K)</c> a prover hands over.</summary>
internal readonly record struct PietrzakClaim(uint[] X, uint[] Y);

