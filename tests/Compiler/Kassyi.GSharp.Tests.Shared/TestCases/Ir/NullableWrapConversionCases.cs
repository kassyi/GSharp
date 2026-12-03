#nullable enable
using System;

namespace NullableWraps;

// Plain methods (no kernel), so that the IR corpus does not count them; IrEffectDifferencesTests builds their IR
public static class Cases
{
    // Two conversions: the user-defined int[] -> Memory<int>, then the wrap into Memory<int>?
    public static void UserDefinedWrap(int[] arr, Memory<int>? target)
    {
        target = arr;
    }

    // One conversion: the user-defined int[] -> Memory<int>
    public static void UserDefinedAlone(int[] arr, Memory<int> target)
    {
        target = arr;
    }

    // One conversion: the numeric int -> long?, no user-defined operator
    public static void NumericWrap(int value, long? target)
    {
        target = value;
    }
}
