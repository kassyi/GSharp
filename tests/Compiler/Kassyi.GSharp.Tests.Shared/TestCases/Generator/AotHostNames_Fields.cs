// Constructed generic structs of every shape that the native shadow names have to tell apart.
public struct Box<T> where T : unmanaged { public T V; }
public struct BoxContext<T> where T : unmanaged { public T V; }
public struct Q { public int X; }
public struct Q<T> where T : unmanaged { public T X; }
public struct Pair<A, B> where A : unmanaged where B : unmanaged { public A F; public B S; }
public struct Pair<A, B, C> where A : unmanaged where B : unmanaged where C : unmanaged { public A F; public B S; public C T; }
public struct P<T> where T : unmanaged { public T V; public struct Inner { public T W; } }
public static class Outer<T> where T : unmanaged { public struct Cell { public T V; } }
public struct @struct { public int V; }
public struct Holder<T> where T : unmanaged { public struct Inner { public int V; } }
public struct Inner { public int V; }
public struct S<T> where T : unmanaged { public class C { public struct Leaf { public int V; } } }
public class Fields
{
    public Box<int> BoxInt;
    public Box<long> BoxLong;
    public BoxContext<int> ContextBox;
    public Pair<Q<int>, int> PairConstructedFirst;
    public Pair<Q, int, int> PairThreeArguments;
    public Pair<Q, Pair<int, int>> PairNested;
    public P<int>.Inner InnerInt;
    public P<long>.Inner InnerLong;
    public Outer<int>.Cell CellInt;
    public Outer<long>.Cell CellLong;
    public Box<int>? NullableBox;
    public (Box<int>, int) TupleBox;
    public Box<int[]> ArrayArgument;
    public Pair<Holder<int>.Inner, Q> NestedArgument;
    public Pair<Holder<int>, Inner, Q> SplitArguments;
    public S<int>.C.Leaf LeafInt;
    public S<long>.C.Leaf LeafLong;
    public Q Plain;
    public @struct Keyword;
}
