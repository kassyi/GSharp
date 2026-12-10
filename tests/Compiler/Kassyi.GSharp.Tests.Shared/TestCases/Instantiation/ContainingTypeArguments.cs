using System.Numerics;

namespace App
{
    public class Outer<T>
    {
        public class Inner<U>
        {
            public class Deep<W>
            {
            }
        }
    }

    // Parameters whose containing type keeps its arguments when the method's type parameters are substituted
    public static class Parameters
    {
        public static int OneLevel<V>(Outer<int>.Inner<V> x) => 1;

        public static int ThreeLevels<U>(Outer<int>.Inner<long>.Deep<U> x) => 1;

        public static int ThreeLevelsMiddle<T, U>(Outer<int>.Inner<T>.Deep<U> x) => 1;

        public static int OuterChanges<V>(Outer<V>.Inner<V> x) => 1;

        public static int OuterOnlyChanges<V>(Outer<V>.Inner<long>.Deep<int> x) => 1;
    }

    public static class Kernels
    {
        public static V OneLevel<V>(Outer<int>.Inner<V> x, V a, V b) where V : IAdditionOperators<V, V, V> => a + b;

        public static V ThreeLevels<V>(Outer<int>.Inner<long>.Deep<V> x, V a, V b)
            where V : IAdditionOperators<V, V, V> => a + b;

        public static V OuterChanges<V>(Outer<V>.Inner<V> x, V a, V b)
            where V : IAdditionOperators<V, V, V> => a + b;
    }
}
