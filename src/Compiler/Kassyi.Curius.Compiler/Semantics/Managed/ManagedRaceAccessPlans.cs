namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>How the code uses a location that the managed path reports (<see cref="ManagedRaceAccess"/>).</summary>
internal enum RaceUse
{
    /// <summary>The use makes no access of its own (a <c>ref</c> argument, <c>&amp;</c>, a receiver of a field).</summary>
    None,

    /// <summary>The value of the location is read.</summary>
    Read,

    /// <summary>The location is the target of a simple assignment.</summary>
    Write,

    /// <summary>The location is read and written (a compound assignment, <c>++</c>, <c>--</c>).</summary>
    Update,

    /// <summary>
    /// The location is the target of <c>??=</c>: it is always read, and written only when the value is assigned.
    /// </summary>
    Coalesce,

    /// <summary>
    /// The value of the location is read through a reference: the receiver of a set accessor that is readonly, which
    /// cannot change it (C# lets such an accessor run on a readonly variable).
    /// </summary>
    ReadReference
}

/// <summary>
/// What an access site does to its memory, as the table of sites records it. The members and their values are those of
/// <c>ManagedRaceAccessKind</c> of Kassyi.Curius.Core.
/// </summary>
internal enum RaceSiteKind
{
    /// <summary>The site reads the location.</summary>
    Read = 0,

    /// <summary>The site writes the location.</summary>
    Write = 1,

    /// <summary>The site reads and writes the location.</summary>
    ReadWrite = 2,

    /// <summary>The site is an atomic operation.</summary>
    Atomic = 3
}

/// <summary>
/// Whether the race detector checks an access site. The members and their values are those of
/// <c>ManagedRaceSiteCheck</c> of Kassyi.Curius.Core, whose documentation says why a site is not checked.
/// </summary>
internal enum RaceSiteCheck
{
    /// <summary>The site is checked.</summary>
    Checked = 0,

    /// <summary>The site reads or writes the receiver of a property of a struct as a whole.</summary>
    AccessorReceiver = 1,

    /// <summary><c>Volatile.Read</c>, <c>Volatile.Write</c> or an access to a <c>volatile</c> field.</summary>
    Volatile = 2,

    /// <summary>A write that is reported before a value that may wait for the other threads is evaluated.</summary>
    WaitingValue = 3
}

/// <summary>
/// The family of an atomic operation. The members and their values are those of <c>ManagedRaceAtomicFamily</c> of
/// Kassyi.Curius.Core, whose documentation says what each one commutes with.
/// </summary>
internal enum RaceAtomicFamily
{
    /// <summary>An integer addition, subtraction, increment or decrement.</summary>
    Add = 0,

    /// <summary>A floating-point addition.</summary>
    FloatAdd = 1,

    /// <summary>A bitwise AND.</summary>
    And = 2,

    /// <summary>A bitwise OR.</summary>
    Or = 3,

    /// <summary>A bitwise exclusive OR.</summary>
    Xor = 4,

    /// <summary>A signed integer minimum.</summary>
    Min = 5,

    /// <summary>A signed integer maximum.</summary>
    Max = 6,

    /// <summary>A floating-point minimum or maximum.</summary>
    FloatMinMax = 7,

    /// <summary><c>Gpu.AtomicInc</c>.</summary>
    IncrementWrap = 8,

    /// <summary><c>Gpu.AtomicDec</c>.</summary>
    DecrementWrap = 9,

    /// <summary>An exchange.</summary>
    Exchange = 10,

    /// <summary>A compare-and-swap.</summary>
    CompareExchange = 11,

    /// <summary>An atomic read.</summary>
    Load = 12,

    /// <summary>An unsigned integer minimum.</summary>
    MinUnsigned = 13,

    /// <summary>An unsigned integer maximum.</summary>
    MaxUnsigned = 14
}

/// <summary>How an atomic call passes what the entry reports.</summary>
internal enum RaceAtomicShape
{
    /// <summary>The call has the location only (an increment, a decrement, an atomic read).</summary>
    NoOperand,

    /// <summary>The call has the location and one operand.</summary>
    Value,

    /// <summary>The call has the location and two operands (a compare-and-swap).</summary>
    Compare
}

/// <summary>
/// What the managed path reports for a location, and in which form.
/// </summary>
/// <param name="Use">How the code uses the location; never <see cref="RaceUse.None"/>.</param>
/// <param name="Type">The type of the location.</param>
/// <param name="OrderedStore">
/// Whether the use is a simple assignment to an array element whose value may write memory: C# checks the element after
/// the value, so the report must come after it too.
/// </param>
/// <param name="IndexType">
/// For an ordered store, the type of the index after C# converts it (<see cref="SpecialType.System_Int32"/>,
/// <see cref="SpecialType.System_UInt32"/>, <see cref="SpecialType.System_Int64"/>, <see cref="SpecialType.System_UInt64"/>
/// or <see cref="SpecialType.System_UIntPtr"/>); <see cref="SpecialType.None"/> otherwise.
/// </param>
/// <param name="IsOutput">
/// Whether the location is an <c>out</c> parameter that the use assigns, which may not be assigned yet and so cannot be
/// passed by <c>ref</c>.
/// </param>
/// <param name="Check">Whether the detector checks the site of the access.</param>
internal readonly record struct RaceLocationPlan(
    RaceUse Use,
    ITypeSymbol Type,
    bool OrderedStore,
    bool IsOutput = false,
    SpecialType IndexType = SpecialType.None,
    RaceSiteCheck Check = RaceSiteCheck.Checked)
{
    /// <summary>The kind the table of sites records for the access.</summary>
    public RaceSiteKind SiteKind => Use switch
    {
        RaceUse.Read or RaceUse.ReadReference => RaceSiteKind.Read,
        RaceUse.Write => RaceSiteKind.Write,
        _ => RaceSiteKind.ReadWrite
    };
}

/// <summary>What the managed path reports for a call of an atomic operation, and how the call is written.</summary>
/// <param name="Family">The family of the operation.</param>
/// <param name="Shape">How the call passes what is reported.</param>
/// <param name="OperandType">The type of the operands, which is the type of the location.</param>
/// <param name="FixedOperand">The operand of a call that has none (1 for an increment or a decrement).</param>
/// <param name="FirstIsExpected">
/// For a compare-and-swap, whether the first operand is the one compared (<c>Gpu.AtomicCAS</c>).
/// </param>
/// <param name="NegateOperand">
/// Whether the value the call adds is the negation of its operand (a subtraction or a decrement), which the report
/// gives as the bit pattern of the value added.
/// </param>
/// <param name="UsesResult">Whether the code uses the value the call returns.</param>
internal readonly record struct RaceAtomicPlan(
    RaceAtomicFamily Family,
    RaceAtomicShape Shape,
    ITypeSymbol OperandType,
    ulong FixedOperand,
    bool FirstIsExpected,
    bool UsesResult,
    bool NegateOperand = false);

/// <summary>
/// A call of <c>Volatile.Read</c> or <c>Volatile.Write</c> on a location: the managed path reports it as a read or a
/// write of that location.
/// </summary>
/// <param name="IsWrite">Whether the call writes the location.</param>
/// <param name="Type">The type of the location.</param>
internal readonly record struct RaceVolatilePlan(bool IsWrite, ITypeSymbol Type);
