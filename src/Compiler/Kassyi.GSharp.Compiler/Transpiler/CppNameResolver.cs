using Kassyi.GSharp.Compiler.Transpiler.Helpers;
using Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Derives the C++ name of every user declaration from its symbol, so that declarations and references always agree and
/// no user name can collide with a C++ keyword, a CUDA built-in, a macro or a name that G# emits itself.
/// </summary>
/// <remarks>
/// GSH0055 rejects <c>__</c> in user identifiers, so names under the <c>__gsharp_</c> families cannot be produced by
/// user code. Function-scope names carry the declaration ordinal so that distinct symbols with the same name stay
/// distinct even when lowering flattens their scopes.
/// </remarks>
internal static class CppNameResolver
{
    private static readonly ConditionalWeakTable<SyntaxNode, int[]> s_declarationPositions = new();

    /// <summary>Resolves the C++ name for <paramref name="symbol"/>, or <paramref name="fallbackName"/> when it is unresolved.</summary>
    public static CppName Resolve(
        ISymbol? symbol,
        string fallbackName,
        ITranspilerDialect dialect,
        int region = 0) => symbol switch
    {
        ILocalSymbol or IParameterSymbol or ILabelSymbol or IMethodSymbol { MethodKind: MethodKind.LocalFunction } =>
            CppName.FunctionScope(GetDeclarationOrdinal(symbol), symbol.Name, region),
        // [WHY] The hidden field of a captured primary constructor parameter (<a>P) is named after the parameter. No
        // member can take that name: a member named like the parameter hides it, and then nothing captures it.
        IFieldSymbol field when StructAbiMembers.TryGetCapturedParameterName(field, out var parameterName) &&
                                IsEmittedStructMember(field, dialect) => CppName.Member(parameterName),
        // [WHY] A property whose accessors use the field keyword keeps its name for the accessor member functions, and
        // C++ allows no data member of the same name, so its backing field is a family of its own
        IFieldSymbol { IsStatic: false } backingField
            when IsEmittedStructMember(symbol, dialect) &&
                 StructAbiMembers.TryGetBackingFieldProperty(backingField, out var property)
            => CppName.BackingField(property.Name),
        IFieldSymbol { IsStatic: false } or IPropertySymbol { IsStatic: false } when IsEmittedStructMember(symbol, dialect)
            => CppName.Member(symbol.Name),
        // An element of a tuple is a field of System_ValueTuple, whatever name the user gave it (TupleElementNames)
        IFieldSymbol { ContainingType.IsTupleType: true } tupleField when TupleElementNames.TrySpell(tupleField) is { } path
            => CppName.Verbatim(path),
        ITypeParameterSymbol parameter => CppName.Global(GlobalCppNames.GetTypeParameterName(parameter)),
        IMethodSymbol method when IsEmittedDeviceFunction(method, dialect) =>
            CppName.Global(GlobalCppNames.GetFunctionName(method)),
        INamedTypeSymbol type when GlobalCppNames.IsEncodedUserType(type, dialect) =>
            CppName.Global(GlobalCppNames.GetTypeName(type)),
        _ => CppName.Verbatim(fallbackName)
    };

    /// <summary>Resolves the C++ name that <paramref name="declarator"/> declares, with the region stamped on it.</summary>
    public static CppName Resolve(VariableDeclaratorSyntax declarator, SemanticModel semanticModel,
        ITranspilerDialect dialect) =>
        ResolveDeclared(declarator, declarator.Identifier, semanticModel, dialect);

    /// <summary>Emits the name declared by <paramref name="declaration"/>.</summary>
    public static void AppendDeclaredName(SyntaxNode declaration, SyntaxToken identifier, ref TranspileContext context) =>
        context.Emitter.Writer.AppendCppName(
            ResolveDeclared(declaration, identifier, context.Query.SemanticModel, context.Emitter.Dialect)
        );

    private static CppName ResolveDeclared(SyntaxNode declaration, SyntaxToken identifier, SemanticModel semanticModel,
        ITranspilerDialect dialect) =>
        Resolve(semanticModel.GetDeclaredSymbol<ISymbol>(declaration), identifier.ValueText, dialect,
            LoweringIdentity.GetRegion(declaration));

    /// <summary>Emits the name that <paramref name="reference"/> binds to.</summary>
    /// <remarks>
    /// Lowering synthesizes references that carry the original span of a declarator rather than of a reference, so the
    /// declared symbol is the fallback.
    /// </remarks>
    public static void AppendReferencedName(SyntaxNode reference, SyntaxToken identifier, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var symbol = model.GetSymbol(reference) ?? model.GetDeclaredSymbol<ISymbol>(reference);
        var region = LoweringIdentity.GetRegion(reference);
        context.Emitter.Writer.AppendCppName(Resolve(symbol, identifier.ValueText, context.Emitter.Dialect, region));
    }

    /// <summary>
    /// The C++ name of the backing field of <paramref name="property"/>, a property whose accessors use the
    /// <c>field</c>
    /// keyword (<see cref="StructAbiMembers.IsFieldBackedProperty"/>).
    /// </summary>
    public static CppName ResolveBackingField(IPropertySymbol property) => CppName.BackingField(property.Name);

    /// <summary>
    /// The C++ name that <paramref name="reference"/> (a name or a member access) writes for <paramref name="symbol"/>:
    /// the backing field when it assigns a property without a setter whose accessors use the <c>field</c> keyword
    /// (<see cref="PropertyAccessorCall.WritesBackingField(SyntaxNode, ISymbol?, ITranspilerDialect)"/>), the name of
    /// the symbol otherwise.
    /// </summary>
    public static CppName ResolveReference(SyntaxNode reference, ISymbol? symbol, string spelling,
        ITranspilerDialect dialect, int region = 0) =>
        symbol is IPropertySymbol property && PropertyAccessorCall.WritesBackingField(reference, symbol, dialect)
            ? ResolveBackingField(property)
            : Resolve(symbol, spelling, dialect, region);

    /// <summary>Emits the name of <paramref name="symbol"/>.</summary>
    public static void AppendSymbolName(ISymbol symbol, ref TranspileContext context) =>
        context.Emitter.Writer.AppendCppName(Resolve(symbol, symbol.Name, context.Emitter.Dialect));

    /// <summary>
    /// Whether a reference to <paramref name="parameter"/> reads the struct member that holds a captured primary
    /// constructor parameter (<c>__gsharp_mb_a</c>) rather than the parameter itself.
    /// </summary>
    /// <remarks>
    /// Only the primary constructor sees the parameter; it is emitted as a factory function
    /// (<see cref="SelfForm.ConstructorSelf"/> is set). Any other member that reads it (a property accessor or
    /// <c>Dispose</c>, emitted as member functions, or an instance device function) reads the hidden field, as in C#.
    /// Another constructor cannot read it (CS9105).
    /// </remarks>
    public static bool IsCapturedParameterReference(IParameterSymbol parameter, ref TranspileContext context) =>
        context.Emitter.StructSelf.Form != SelfForm.ConstructorSelf &&
        parameter.ContainingSymbol is IMethodSymbol constructor &&
        constructor.IsPrimaryConstructor() &&
        constructor.ContainingType is { } type &&
        GlobalCppNames.IsEncodedUserType(type, context.Emitter.Dialect);

    /// <summary>
    /// Writes <paramref name="name"/>. A name that contains a character outside ASCII is written in the escaped family
    /// of its kind (<see cref="GSharpInternalNames.Renamed.EscapedIdentifierPrefix"/> and the others) with its body
    /// escaped, because the code page that MSVC and nvcc read a source file in is not UTF-8 on every machine; a name of
    /// ASCII characters only is written as it always was.
    /// </summary>
    public static ref readonly SourceWriter AppendCppName(this in SourceWriter writer, in CppName name)
    {
        var escaped = name.Kind is CppNameKind.FunctionScope or CppNameKind.Member or CppNameKind.BackingField &&
                      !IsAscii(name.Name);
        switch (name.Kind)
        {
            case CppNameKind.FunctionScope:
                if (name.Region > 0)
                {
                    writer.Append(escaped
                            ? GSharpInternalNames.Renamed.EscapedInlinedIdentifierPrefix
                            : GSharpInternalNames.Renamed.InlinedIdentifierPrefix)
                        .Append(name.Region)
                        .Append('_');
                }
                else
                {
                    writer.Append(escaped
                        ? GSharpInternalNames.Renamed.EscapedIdentifierPrefix
                        : GSharpInternalNames.Renamed.IdentifierPrefix);
                }

                if (name.Ordinal >= 0)
                {
                    writer.Append(name.Ordinal).Append('_');
                }

                break;
            case CppNameKind.Member:
                writer.Append(escaped
                    ? GSharpInternalNames.Renamed.EscapedMemberPrefix
                    : GSharpInternalNames.Renamed.MemberPrefix);
                break;
            case CppNameKind.BackingField:
                writer.Append(escaped
                    ? GSharpInternalNames.Renamed.EscapedBackingFieldPrefix
                    : GSharpInternalNames.Renamed.BackingFieldPrefix);
                break;
        }

        if (escaped)
        {
            GSharpNameEncoding.AppendEscapedName(writer, name.Name);
        }
        else
        {
            writer.Append(name.Name);
        }

        return ref writer;
    }

    private static bool IsAscii(string name)
    {
        foreach (var c in name)
        {
            if (c > 0x7F)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="method"/> is a <c>[GpuDeviceFunction]</c> that G# emits as a global C++ function, rather
    /// than an intrinsic that the dialect maps to a built-in.
    /// </summary>
    public static bool IsEmittedDeviceFunction(IMethodSymbol method, ITranspilerDialect dialect) =>
        DeviceFunctionTargets.IsEmittedDeviceFunction(method, dialect);

    private static bool IsEmittedStructMember(ISymbol member, ITranspilerDialect dialect) =>
        member.ContainingType is { } type && GlobalCppNames.IsEncodedUserType(type, dialect);

    private static int GetDeclarationOrdinal(ISymbol symbol)
    {
        if (symbol.Locations.Length == 0 || symbol.Locations[0] is not { IsInSource: true, SourceTree: { } tree } location)
        {
            return -1;
        }

        var method = GetDeclaringMethodSyntax(symbol, tree, location.SourceSpan);
        if (method == null)
        {
            return -1;
        }

        var positions = s_declarationPositions.GetValue(method, CollectDeclarationPositions);
        var index = Array.BinarySearch(positions, location.SourceSpan.Start);
        return index >= 0 ? index : -1;
    }

    private static SyntaxNode? GetDeclaringMethodSyntax(ISymbol symbol, SyntaxTree tree, TextSpan span)
    {
        var container = symbol.ContainingSymbol;
        while (container is IMethodSymbol { MethodKind: MethodKind.LambdaMethod or MethodKind.LocalFunction })
        {
            container = container.ContainingSymbol;
        }

        if (container == null)
        {
            return null;
        }

        return container.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .FirstOrDefault(
                (Tree: tree, Span: span),
                static (reference, s) => reference.SyntaxTree == s.Tree && reference.Span.Contains(s.Span)
            )?.GetSyntax();
    }

    // [WHY] Ordinals come from identifier positions rather than from symbols, because symbols obtained from different
    // semantic models (signature, body, CPU launcher) are not guaranteed to compare equal.
    private static int[] CollectDeclarationPositions(SyntaxNode method)
    {
        var positions = ImmutableArray.CreateBuilder<int>();
        method.DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Select(GetDeclaredIdentifier)
            .Where(static identifier => !identifier.IsKind(SyntaxKind.None) && !identifier.IsMissing)
            .Select(static identifier => identifier.SpanStart)
            .AddTo(positions);

        var result = positions.ToArray();
        Array.Sort(result);
        return result;
    }

    /// <summary>
    /// The name that <paramref name="node"/> declares when it is a declaration that receives a function-scope ordinal
    /// (parameter, local, pattern variable, foreach variable, local function, label, catch variable); default for any
    /// other node.
    /// </summary>
    internal static SyntaxToken GetDeclaredIdentifier(SyntaxNode node) =>
        node switch
        {
            ParameterSyntax p => p.Identifier,
            VariableDeclaratorSyntax v => v.Identifier,
            SingleVariableDesignationSyntax d => d.Identifier,
            ForEachStatementSyntax f => f.Identifier,
            LocalFunctionStatementSyntax l => l.Identifier,
            LabeledStatementSyntax l => l.Identifier,
            CatchDeclarationSyntax c => c.Identifier,
            _ => default
        };
}
