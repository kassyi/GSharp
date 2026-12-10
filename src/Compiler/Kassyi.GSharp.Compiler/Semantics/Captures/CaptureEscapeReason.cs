namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>Why a captured variable cannot be copied into the closure that kept it past its scope.</summary>
internal enum CaptureEscapeReason
{
    /// <summary>The variable can change after the closure is made, so a copy would not see the change.</summary>
    WrittenAfterCapture,

    /// <summary>A local function that the closure calls captures the variable, and that function is not
    /// copied.</summary>
    LocalFunction
}
