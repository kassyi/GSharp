using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>The length of a stack array or an <c>[InlineArray]</c> and the place where <c>__gsharp_element_index</c> reports an index outside it.</summary>
internal readonly record struct ElementBound(int Length, NullCheckSite Site);
