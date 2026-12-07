namespace Kassyi.ZeroAlloc.Linq
{
    public static class LookalikeProbe
    {
        public static int Count() => 0;
    }
}

namespace App.Kassyi.ZeroAlloc.Linq
{
    // The same names under another namespace: not the StackLinq library
    public static class LookalikeProbe
    {
        public static int Count() => 0;
    }
}
