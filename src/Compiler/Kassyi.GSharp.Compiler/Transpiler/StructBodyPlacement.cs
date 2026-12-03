namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>Where the body of a member function of a struct is written (<see cref="StructEmissionGroup.DefersBodies"/>).</summary>
internal enum StructBodyPlacement
{
    /// <summary>With the definition, as every struct outside a cycle.</summary>
    Inline,

    /// <summary>Only the declaration, in the definition of a struct of a cycle.</summary>
    Declaration,

    /// <summary>The body, after every definition of the cycle.</summary>
    Definition
}
