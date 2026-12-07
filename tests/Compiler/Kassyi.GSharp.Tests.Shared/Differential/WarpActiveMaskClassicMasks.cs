#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>The classic masks of the <c>Warp.ActiveMask()</c> kernels that several test projects check.</summary>
internal static class WarpActiveMaskClassicMasks
{
    // BreakBlockInConstantLoopKernel and its copies in a local function, a lambda and the like. Slots: 0..3 per iteration,
    // 4 the break block, 5 after
    public static uint[] BreakBlockInConstantLoop() =>
        Lanes(32, static _ => true, 0xFFFFFFFFu)
            .Concat(Lanes(32, static t => (t & 3) >= 1, 0xEEEEEEEEu))
            .Concat(Lanes(32, static t => (t & 3) >= 2, 0xCCCCCCCCu))
            .Concat(Lanes(32, static t => (t & 3) == 3, 0x88888888u))
            .Concat(Enumerable.Range(0, 32).Select(static t => 0x11111111u << (t & 3)))
            .Concat(Lanes(32, static _ => true, 0xFFFFFFFFu))
            .ToArray();

    // A loop without a break whose lane leaves it after (t & 3) + 1 iterations; slots 0..3 per iteration
    public static uint[] VariantBoundLoop() =>
        BreakBlockInConstantLoop().Take(128).ToArray();


    // The GPU result must hold the calling lane and no lane that the classic value lacks, in the slots from
    // classicBoundsFrom to classicBoundsTo (exclusive); the other slots must match classic exactly
    public static void AssertWithinClassicBounds(uint[] output, uint[] classic, Func<int, int> lane,
        int classicBoundsFrom, int classicBoundsTo)
    {
        for (int i = 0; i < output.Length; i++)
        {
            if (i < classicBoundsFrom || i >= classicBoundsTo)
            {
                Assert.Equal(classic[i], output[i]);
                continue;
            }

            var own = 1u << (lane(i) & 31);
            Assert.True(
                classic[i] == 0u ? output[i] == 0u : (output[i] & own) != 0u && (output[i] & ~classic[i]) == 0u,
                $"entry {i} is 0x{output[i]:X8}, not within 0x{classic[i]:X8} with lane {lane(i) & 31}");
        }
    }

    private static uint[] Lanes(int lanes, Func<int, bool> select, uint value) =>
        Enumerable.Range(0, lanes).Select(t => select(t) ? value : 0u).ToArray();
}
