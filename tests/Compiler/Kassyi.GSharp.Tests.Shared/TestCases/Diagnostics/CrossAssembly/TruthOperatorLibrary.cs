using Kassyi.GSharp.Core;

namespace XasmLib
{
    public struct Truthy
    {
        public int V;

        public static bool operator true(Truthy h) => h.V > 0;

        public static bool operator false(Truthy h) => h.V <= 0;
    }
}
