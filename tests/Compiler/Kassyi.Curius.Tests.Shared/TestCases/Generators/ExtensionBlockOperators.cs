using Kassyi.Curius.Core;

namespace ExtensionBlockOperatorCase;

public struct Vec
{
    public int X;
}

public static partial class VecExt
{
    extension(Vec)
    {
        public static Vec operator +(Vec a, Vec b) => new Vec { X = a.X + b.X };

        public static Vec operator -(Vec a) => new Vec { X = -a.X };

        public static Vec operator ++(Vec a) => new Vec { X = a.X + 1 };

        public static bool operator ==(Vec a, Vec b) => a.X == b.X;

        public static bool operator !=(Vec a, Vec b) => a.X != b.X;
    }
}

public static partial class Kern
{
    [GpuKernel]
    public static void Run(Vec[] v, int[] o)
    {
        Vec a = v[0] + v[1];
        Vec b = -a;
        b++;
        a += b;
        o[0] = a == b ? 1 : 0;
    }
}
