#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures
{
    public struct PatternPoint
    {
        public int X;
    }

    public static partial class CSharp7PatternKernels
    {
        // Declaration patterns of C# 7 on int, long, Nullable and a struct, in a condition, a negation, a loop
        // condition and a conditional expression. On a Nullable the pattern really fails for some threads; on the
        // other operands it is true by the static type. The pattern variables are used only in the expression that declares
        // them; a pattern variable used after a barrier is not part of this test.
        [GpuKernel]
        public static void DeclarationPatternKernel(int[] o)
        {
            int t = ThreadIndex.X;
            int v = t - 16;
            long w = v;
            int? n = t % 2 == 0 ? t : null;
            var pt = new PatternPoint { X = t };
            long? maybeLong = t % 3 == 0 ? t : null;
            PatternPoint? maybePoint = null;
            if (t % 4 == 0)
            {
                maybePoint = new PatternPoint { X = t };
            }

            int positive = v is int i && i > 0 ? i : -1;
            int nullableValue = n is int m ? m : -99;
            nullableValue += n is null ? 1000 : 0;
            int negated = !(v is int j) ? 0 : j + 1;
            int loop = 0;
            int k = t;
            while (k is int s && s > 0)
            {
                loop += s;
                k -= 7;
            }

            int either = (v is int p && p > 0) || (v is int q && q < -8) ? 1 : 0;
            int wide = w is long l && l < 0 ? (int)-l : 99;
            int structValue = pt is PatternPoint r ? r.X + 1 : 0;
            int nullableLong = maybeLong is long ml ? (int)ml : -7;
            int nullablePoint = maybePoint is PatternPoint mp ? mp.X + 1 : -8;
            Gpu.SyncThreads();
            o[t] = positive;
            o[t + 32] = nullableValue;
            o[t + 64] = negated;
            o[t + 96] = loop;
            o[t + 128] = either;
            o[t + 160] = wide;
            o[t + 192] = structValue;
            o[t + 224] = nullableLong;
            o[t + 256] = nullablePoint;
        }
    }
}
