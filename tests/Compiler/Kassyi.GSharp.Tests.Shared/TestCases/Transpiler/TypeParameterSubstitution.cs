#pragma warning disable CS0693 // Hider deliberately reuses the name of the type parameter it hides
namespace Kassyi.GSharp.Tests.TestCases.TypeParameterSubstitution;

public struct Outer<TO>
{
    public struct Inner<TI>
    {
        public int X;

        public int Twice() => X * 2;
    }

    public struct Plain
    {
        public int Y;
    }
}

public struct Deep<TA>
{
    public struct Mid<TB>
    {
        public struct Leaf<TC>
        {
            public int Z;
        }
    }
}

public struct Hider<T>
{
    public struct Inner<T>
    {
        public int W;
    }
}

public static class Wrapper<T>
{
    public struct Box
    {
        public T Value;
    }
}

public struct Holder<T>
{
    public Outer<int>.Inner<T> Field;
    public Outer<int>.Inner<T>[] Array;
}

public static class Uses
{
    public static void Probe<T>(Outer<int>.Inner<T> nested, Outer<int>.Inner<T>[] array, Deep<int>.Mid<T>.Leaf<long> deep,
        Outer<T>.Plain plain, T[] plainArray, T[,] matrix)
    {
    }

    public static void Closed(Outer<int>.Inner<long> nested, int[] array, Outer<int>.Plain plain, Holder<string> holder, Wrapper<int>.Box box)
    {
    }
}
