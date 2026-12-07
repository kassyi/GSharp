namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>The native shadow struct and the marshaling methods of one user struct, as the wrapper declares them.</summary>
/// <param name="AotStructPath">The <c>AotContexts</c> path, which identifies the struct within a class.</param>
/// <param name="CudaText">The CUDA declaration and the <c>Marshal_</c> / <c>Unmarshal_</c> methods.</param>
/// <param name="CpuText">The CPU declaration and the <c>Marshal_</c> / <c>Unmarshal_</c> methods.</param>
/// <param name="Accessibility">
/// The widest accessibility of the <c>AotContexts</c> class under which its members for the struct, all public, name
/// only types at least as accessible as themselves (<see cref="GeneratedMemberAccessibility"/>).
/// </param>
/// <param name="CudaResolves">
/// Whether <paramref name="CudaText"/> also has the <c>Unmarshal_</c> overloads that resolve the arrays a kernel
/// assigned (<see cref="HeldArrayGate"/>).
/// </param>
/// <param name="CpuResolves">The same for <paramref name="CpuText"/>.</param>
internal readonly record struct StructHostSource(
    string AotStructPath,
    string CudaText,
    string CpuText,
    Accessibility Accessibility,
    bool CudaResolves = false,
    bool CpuResolves = false)
{
    public string GetText(bool isCuda) => isCuda ? CudaText : CpuText;

    /// <summary>
    /// The text of one struct for a class whose kernels rendered it as <paramref name="kept"/> and
    /// <paramref name="other"/>: for each dialect, the text with the resolving overloads, which has every method of the
    /// other, or else the one with any text.
    /// </summary>
    /// <remarks>
    /// One kernel may convert an array of the struct on CUDA only (no CPU text), another pass the struct on the CPU too.
    /// </remarks>
    public static StructHostSource Merge(in StructHostSource kept, in StructHostSource other)
    {
        var cuda = other.CudaResolves && !kept.CudaResolves;
        var cpu = CpuRank(other) > CpuRank(kept);
        return kept with
        {
            CudaText = cuda ? other.CudaText : kept.CudaText,
            CudaResolves = kept.CudaResolves || other.CudaResolves,
            CpuText = cpu ? other.CpuText : kept.CpuText,
            CpuResolves = cpu ? other.CpuResolves : kept.CpuResolves
        };
    }

    private static int CpuRank(in StructHostSource source) =>
        source.CpuText.Length == 0 ? 0 : source.CpuResolves ? 2 : 1;
}
