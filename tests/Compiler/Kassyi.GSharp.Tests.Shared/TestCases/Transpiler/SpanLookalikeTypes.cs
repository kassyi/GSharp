namespace System
{
    // Types named like the span types but with another number of type arguments: not the BCL span types
    public struct Span<TFirst, TSecond>
    {
    }

    public struct ReadOnlySpan
    {
    }
}

namespace App
{
    public static class SpanProbe
    {
        public static System.Span<int> Real;
        public static System.ReadOnlySpan<int> RealReadOnly;
        public static System.Span<int, int> TwoArguments;
        public static System.ReadOnlySpan NoArguments;
    }
}
