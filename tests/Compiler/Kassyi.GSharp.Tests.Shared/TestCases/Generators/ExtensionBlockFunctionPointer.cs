namespace ExtensionBlockPointerCase;

// A function pointer signature is a method symbol with no containing type
public static unsafe class FunctionPointers
{
    public static delegate*<int, int> Pointer;
}
