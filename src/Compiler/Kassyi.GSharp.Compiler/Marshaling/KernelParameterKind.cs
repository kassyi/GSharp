namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>How a kernel parameter crosses from the host to the device.</summary>
internal enum KernelParameterKind
{
    /// <summary>Passed by value.</summary>
    Scalar,

    /// <summary>
    /// A <c>ref</c> / <c>out</c> parameter that is not a user struct: copied through a device allocation.
    /// </summary>
    RefScalar,

    /// <summary>
    /// An array-like parameter (see <see cref="ArrayContainerKind"/>): copied as a <c>GSharpArray</c>.
    /// </summary>
    Array,

    /// <summary>
    /// An array-like <c>ref</c> or <c>out</c> parameter that the kernel may assign
    /// (<c>ArrayReferenceParameters.IsWritten</c>): marshaled as <see cref="Array"/>, and passed as the address of a
    /// slot that holds its <c>GSharpArray</c>, which the launcher reads back and resolves to one of the launch's arrays.
    /// </summary>
    ArrayReference,

    /// <summary>A user struct, by value or by reference, marshaled through its native shadow struct.</summary>
    CustomStruct
}
