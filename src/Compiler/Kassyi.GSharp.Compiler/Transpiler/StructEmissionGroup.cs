namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Structs that C++ must define together (<see cref="StructOrdering.GetEmissionGroups(IEnumerable{INamedTypeSymbol}, Compilation)"/>).
/// </summary>
/// <param name="Structs">The structs, each after the structs whose complete type it needs.</param>
/// <param name="DefersBodies">
/// Whether the structs depend on each other through a cycle of bodies (a getter or constructor of one creating the
/// other): the group is then written as forward declarations, the definitions with the member functions only declared,
/// then the bodies.
/// </param>
internal readonly record struct StructEmissionGroup(ImmutableArray<INamedTypeSymbol> Structs, bool DefersBodies);
