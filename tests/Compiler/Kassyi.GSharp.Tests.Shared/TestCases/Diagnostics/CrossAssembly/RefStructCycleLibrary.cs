namespace XasmLib
{
    // Two ref structs whose conversions create each other: C++ needs both declared before either conversion's body
    public ref struct CycleA
    {
        public int V;

        public static implicit operator CycleA(CycleB b) => new CycleA { V = b.W + 1 };
    }

    public ref struct CycleB
    {
        public int W;

        public static implicit operator CycleB(CycleA a) => new CycleB { W = a.V * 2 };
    }
}
