namespace Kassyi.GSharp.Compiler.Ir.Classifying;

/// <summary>
/// The implicit numeric conversions of C# (C# spec §10.2.3), which never overflow, so a checked context cannot make
/// them throw. Roslyn classifies a cast that does one (<c>(long)i</c>) as the same implicit conversion.
/// </summary>
internal static class IrImplicitNumericConversions
{
    // One bit per target type, at the position of its SpecialType value (all of them are below 64).
    private const ulong ToShort = 1UL << (int)SpecialType.System_Int16;
    private const ulong ToUShort = 1UL << (int)SpecialType.System_UInt16;
    private const ulong ToInt = 1UL << (int)SpecialType.System_Int32;
    private const ulong ToUInt = 1UL << (int)SpecialType.System_UInt32;
    private const ulong ToLong = 1UL << (int)SpecialType.System_Int64;
    private const ulong ToULong = 1UL << (int)SpecialType.System_UInt64;
    private const ulong ToNInt = 1UL << (int)SpecialType.System_IntPtr;
    private const ulong ToNUInt = 1UL << (int)SpecialType.System_UIntPtr;
    private const ulong ToFloat = 1UL << (int)SpecialType.System_Single;
    private const ulong ToDouble = 1UL << (int)SpecialType.System_Double;
    private const ulong ToDecimal = 1UL << (int)SpecialType.System_Decimal;
    private const ulong ToReal = ToFloat | ToDouble | ToDecimal;

    /// <summary>
    /// Whether C# has an implicit numeric conversion from <paramref name="from"/> to <paramref name="to"/>.
    /// </summary>
    public static bool Exists(ITypeSymbol? from, ITypeSymbol? to)
    {
        int target = (int)(to?.SpecialType ?? SpecialType.None);
        return target < 64 && ((TargetsOf(from?.SpecialType ?? SpecialType.None) >> target) & 1) != 0;
    }

    /// <summary>
    /// The targets of the implicit numeric conversions from <paramref name="source"/>. The arms follow the table of
    /// C# spec §10.2.3: one line per source type, the targets in the order of the spec.
    /// </summary>
    private static ulong TargetsOf(SpecialType source) => source switch
    {
        SpecialType.System_SByte => ToShort | ToInt | ToLong | ToReal | ToNInt,
        SpecialType.System_Byte => ToShort | ToUShort | ToInt | ToUInt | ToLong | ToULong | ToReal | ToNInt | ToNUInt,
        SpecialType.System_Int16 => ToInt | ToLong | ToReal | ToNInt,
        SpecialType.System_UInt16 => ToInt | ToUInt | ToLong | ToULong | ToReal | ToNInt | ToNUInt,
        SpecialType.System_Char => ToUShort | ToInt | ToUInt | ToLong | ToULong | ToReal | ToNInt | ToNUInt,
        SpecialType.System_Int32 => ToLong | ToReal | ToNInt,
        SpecialType.System_UInt32 => ToLong | ToULong | ToReal | ToNUInt,
        SpecialType.System_Int64 => ToReal,
        SpecialType.System_UInt64 => ToReal,
        SpecialType.System_IntPtr => ToLong | ToReal,
        SpecialType.System_UIntPtr => ToULong | ToReal,
        SpecialType.System_Single => ToDouble,
        _ => 0
    };
}
