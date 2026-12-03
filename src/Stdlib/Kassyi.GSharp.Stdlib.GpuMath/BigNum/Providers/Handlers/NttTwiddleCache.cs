using System.Collections.Concurrent;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The twiddle factors of the cooperative NTT, uploaded once per CUDA context, transform length and number of residue
/// columns and kept for the next kernel launch of the same shape.
/// </summary>
internal sealed class NttTwiddleCache
{
    // The twiddle factors of the cooperative NTT per CUDA context, transform length and number of residue columns.
    // Device memory belongs to the context it was allocated in, and the cache serves every workspace, isolated
    // contexts included, so the key holds the number of the context the upload allocates in (0 in CPU fallback mode,
    // where the pointers are host addresses). A kernel of two columns and one of three keep tables of their own: the
    // three-column kernels run at half the length of the two-column one, so a shared entry would hold a table that
    // one of its users never reads.
    private readonly ConcurrentDictionary<(long ContextId, int Length, int ResidueCount), Lazy<Entry>>
        _entries = new();

    // The twiddle tables of one transform length: the table of each residue column's prime (as many words as the
    // length), back to back in prime order, forward and inverse.
    internal sealed class Entry
    {
        public GSharpArrayProxy Forward { get; init; }
        public GSharpArrayProxy Inverse { get; init; }
    }

    /// <summary>
    /// Returns the twiddle factors of transform length <paramref name="m"/> for a kernel of
    /// <paramref name="residueCount"/> residue columns (the tables of the first <paramref name="residueCount"/> NTT
    /// primes) in the context current for this thread, uploading them through <paramref name="workspace"/> the first
    /// time; a failed upload is not kept and frees what it allocated.
    /// </summary>
    internal Entry GetOrCreate(GpuWorkspace workspace, int m, int residueCount)
    {
        var key = (CudaModuleCache.CurrentContextId, m, residueCount);
        var lazy = _entries.GetOrAdd(key, k => new Lazy<Entry>(() =>
        {
            var (dForward, dInverse) = UploadTwiddles(workspace, k.Length, k.ResidueCount);
            try
            {
                workspace.Provider.SynchronizeStream(workspace.Stream);
            }
            catch
            {
                FreeTwiddles(workspace, dForward, dInverse);
                throw;
            }

            var words = k.ResidueCount * k.Length;
            return new Entry
            {
                Forward = new GSharpArrayProxy(dForward, words),
                Inverse = new GSharpArrayProxy(dInverse, words)
            };
        }));

        try
        {
            return lazy.Value;
        }
        catch
        {
            // Lazy keeps the exception; drop it so that the next call uploads again
            _entries.TryRemove(new KeyValuePair<(long, int, int), Lazy<Entry>>(key, lazy));
            throw;
        }
    }

    /// <summary>
    /// Forgets the twiddle factors of the context numbered <paramref name="contextId"/>, which is being destroyed; its
    /// device memory goes with the context.
    /// </summary>
    internal void Forget(long contextId)
    {
        foreach (var key in _entries.Keys)
        {
            if (key.ContextId == contextId)
            {
                _entries.TryRemove(key, out _);
            }
        }
    }

    /// <summary>
    /// The number of (transform length, residue count) pairs with twiddle factors kept for the context numbered
    /// <paramref name="contextId"/>.
    /// </summary>
    internal int Count(long contextId)
    {
        var count = 0;
        foreach (var key in _entries.Keys)
        {
            if (key.ContextId == contextId)
            {
                count++;
            }
        }

        return count;
    }

    private static (IntPtr Forward, IntPtr Inverse) UploadTwiddles(GpuWorkspace workspace, int m, int residueCount)
    {
        var words = residueCount * m;
        var forward = new uint[words];
        var inverse = new uint[words];

        for (var residue = 0; residue < residueCount; residue++)
        {
            var spec = Ntt35ConvolutionLauncher.PrimeModulusSpec.All[residue];
            var prime = spec.Prime;
            var w = Ntt35ConvolutionLauncher.PrimeModulusSpec.ModPowScalar(
                spec.PrimitiveRoot, (prime - 1u) / (uint)m, prime);
            var iw = Ntt35ConvolutionLauncher.PrimeModulusSpec.ModPowScalar(w, prime - 2u, prime);

            ulong currentWeight = 1;
            ulong currentInverseWeight = 1;
            var tableStart = residue * m;
            for (var i = 0; i < m; i++)
            {
                forward[tableStart + i] = (uint)currentWeight;
                inverse[tableStart + i] = (uint)currentInverseWeight;
                currentWeight = (currentWeight * w) % prime;
                currentInverseWeight = (currentInverseWeight * iw) % prime;
            }
        }

        var dForward = workspace.Provider.AllocateMemory(words);
        var dInverse = IntPtr.Zero;
        try
        {
            dInverse = workspace.Provider.AllocateMemory(words);
            workspace.Provider.CopyHostToDevice(dForward, forward, words, workspace.Stream);
            workspace.Provider.CopyHostToDevice(dInverse, inverse, words, workspace.Stream);
            return (dForward, dInverse);
        }
        catch
        {
            FreeTwiddles(workspace, dForward, dInverse);
            throw;
        }
    }

    // Frees the tables of an upload that failed; a table that was never allocated is the null pointer.
    private static void FreeTwiddles(GpuWorkspace workspace, IntPtr forward, IntPtr inverse)
    {
        if (inverse != IntPtr.Zero)
        {
            workspace.Provider.FreeMemory(inverse);
        }

        workspace.Provider.FreeMemory(forward);
    }
}
