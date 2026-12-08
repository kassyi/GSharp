using System.ComponentModel;

namespace Kassyi.GSharp.Core;

/// <summary>
/// What the race detector of a block state held when a grid ended, for the tests that capture the launches of the managed
/// path.
/// </summary>
/// <param name="OrderDependent">Whether the launch met a pair of atomic updates whose result depends on their order.</param>
/// <param name="Pages">The pages of the shadow that the ranges held just before the grid ended.</param>
/// <param name="Extensions">The extensions of the shadow that the last epoch used.</param>
/// <param name="PooledBytes">The bytes of pages and extensions that the detector kept for the next launch.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct ManagedRaceLaunchStats(bool OrderDependent, int Pages, int Extensions, long PooledBytes);
