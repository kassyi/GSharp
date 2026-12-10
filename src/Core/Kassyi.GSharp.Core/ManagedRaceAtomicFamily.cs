using System.ComponentModel;

namespace Kassyi.GSharp.Core;

/// <summary>
/// The kind of an atomic operation as the managed path reports it to the race entry
/// (<see cref="ManagedGpuContext.__gsharp_race_atomic"/>): the operations of one family on one address that no
/// ordering separates give the same final value in every order, as long as none of them uses its result. For
/// generated code and the Core implementation only.
/// </summary>
/// <remarks>
/// An operation with the same family and the same operand as another one is also its equal: composing a function with
/// itself does not depend on the order, which is why the operand is reported. An operation whose result the caller
/// uses is not commutative with any other operation on the address, whatever its family.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public enum ManagedRaceAtomicFamily
{
    /// <summary>
    /// An integer addition, subtraction, increment or decrement (<c>Gpu.AtomicAdd</c> of an integer,
    /// <c>Gpu.AtomicSub</c>, <c>Gpu.ReductionAdd</c> of an integer, <c>Interlocked.Add</c>,
    /// <c>Interlocked.Increment</c>, <c>Interlocked.Decrement</c>). They commute with each other: addition in
    /// Z/2^n. The operand is the value added, as a bit pattern of the size of the location: the negated value for a
    /// subtraction or a decrement (all ones for a decrement), <c>1</c> for an increment.
    /// </summary>
    Add,

    /// <summary>
    /// A floating-point addition (<c>Gpu.AtomicAdd</c> and <c>Gpu.ReductionAdd</c> of a <see cref="float"/>). It is
    /// not associative, so it commutes only with an operation of the same family and the same operand. The operand is
    /// the bit pattern of the value added.
    /// </summary>
    FloatAdd,

    /// <summary>A bitwise AND (<c>Gpu.AtomicAnd</c>, <c>Interlocked.And</c>). It commutes with another AND.</summary>
    And,

    /// <summary>A bitwise OR (<c>Gpu.AtomicOr</c>, <c>Interlocked.Or</c>). It commutes with another OR.</summary>
    Or,

    /// <summary>A bitwise exclusive OR (<c>Gpu.AtomicXor</c>). It commutes with another exclusive OR.</summary>
    Xor,

    /// <summary>
    /// A signed integer minimum (<c>Gpu.AtomicMin</c> of a signed type). It commutes with another signed minimum, not with
    /// an unsigned one, which orders the same bits differently.
    /// </summary>
    Min,

    /// <summary>
    /// A signed integer maximum (<c>Gpu.AtomicMax</c> of a signed type). It commutes with another signed maximum.
    /// </summary>
    Max,

    /// <summary>
    /// A floating-point minimum or maximum. It is its own family, never commutative with a different operation,
    /// because a NaN and the two zeros do not order the way the integers do. No G# API reports it today: it exists
    /// so that the entry does not have to change when one does.
    /// </summary>
    FloatMinMax,

    /// <summary>
    /// <c>Gpu.AtomicInc</c>: <c>old &gt;= limit ? 0 : old + 1</c>. It is not an addition, so it commutes only with an
    /// operation of the same family and the same operand. The operand is the limit.
    /// </summary>
    IncrementWrap,

    /// <summary>
    /// <c>Gpu.AtomicDec</c>: <c>(old == 0 || old &gt; limit) ? limit : old - 1</c>. It commutes only with an operation of
    /// the same family and the same operand. The operand is the limit.
    /// </summary>
    DecrementWrap,

    /// <summary>
    /// An exchange (<c>Gpu.AtomicExch</c>, <c>Interlocked.Exchange</c>). It commutes only with an exchange of the same
    /// value. The operand is the bit pattern of the value stored.
    /// </summary>
    Exchange,

    /// <summary>
    /// A compare-and-swap (<c>Gpu.AtomicCAS</c>, <c>Interlocked.CompareExchange</c>). It commutes only with a
    /// compare-and-swap of the same pair. The operand is the value stored and the second operand the value compared
    /// with, each exactly.
    /// </summary>
    CompareExchange,

    /// <summary>
    /// An atomic read (<c>Interlocked.Read</c>). It changes nothing, but its result is the point of the call, so the
    /// report says that the result is used.
    /// </summary>
    Load,

    /// <summary>
    /// An unsigned integer minimum (<c>Gpu.AtomicMin</c> of an unsigned type). It commutes with another unsigned minimum.
    /// </summary>
    MinUnsigned,

    /// <summary>
    /// An unsigned integer maximum (<c>Gpu.AtomicMax</c> of an unsigned type). It commutes with another unsigned maximum.
    /// </summary>
    MaxUnsigned
}
