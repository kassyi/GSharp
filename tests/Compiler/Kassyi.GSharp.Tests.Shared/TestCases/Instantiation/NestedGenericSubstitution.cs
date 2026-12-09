namespace NestedSubstitution
{
    public class Outer<T>
    {
        public class Inner<U>
        {
        }
    }

    public static class Host
    {
        // The parameter is a generic type nested in a constructed generic type, with the method's own parameter
        public static void Take<V>(Outer<int>.Inner<V> value)
        {
        }
    }
}
