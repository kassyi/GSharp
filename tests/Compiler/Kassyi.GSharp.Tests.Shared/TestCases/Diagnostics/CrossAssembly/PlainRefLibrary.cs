namespace PlainLib
{
    // A library built without G#: it references neither Kassyi.GSharp.Core nor records anything
    public ref struct PlainRef
    {
        public int V;

        public static implicit operator PlainRef(int x) => new PlainRef { V = x * 2 };
    }
}
