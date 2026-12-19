using Kassyi.Curius.Compiler.Models;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Diagnostics.Host;

/// <summary>
/// Reports the uses of a property or an indexer of a generic struct that declares <c>SharedMemory&lt;T&gt;</c> that
/// managed execution runs outside the type-key scope of their closed struct (CURI0128), and the same for a conversion
/// or a truth test (<c>operator true</c>) of such a struct.
/// </summary>
/// <remarks>
/// [WHY] CUDA and the native CPU path emit such an accessor for each closed struct type, so its declarations are one
/// buffer per closed type. The managed path runs the one compiled accessor inside a type-key scope that it opens around
/// each use in a kernel or a device function body that it copies (<see cref="ManagedTypeKeyedMembers"/>, #543). The
/// other members of a struct run as the user wrote them, inside the scope of whatever called them: only an accessor or
/// a constructor of the same closed struct is in the right scope there. A use without <c>this.</c> in a copied device
/// function of the struct, and a deconstruction, a creation or a <c>with</c> that runs members of two closed structs,
/// have no scope either. A device function that such a member calls runs as written too, without the scopes of its copy
/// (<see cref="TypeKeyedUnscopedCalls"/>). The warning stands only where the project builds the CPU paths: CUDA gives
/// every use its own closed type's buffer.
/// <para>
/// A conversion or a truth test has no member access to wrap; the managed copy wraps the expression that C# converts or
/// tests (<see cref="ManagedTypeKeyedMembers.FindOperatorScopes"/>). The ones that run without an expression of their
/// own (the elements of a <c>foreach</c>, the conversions of a compound assignment, the items of a spread element, the
/// test of the left operand of <c>&amp;&amp;</c> and <c>||</c>) and the ones whose result is a ref struct have no
/// scope, so they are reported where a copied body holds them.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class SharedMemoryTypeKeyScopeAnalyzer : DiagnosticAnalyzer
{
    private enum MemberKind
    {
        // A property or indexer accessor, a constructor, a conversion or a truth operator: it runs inside the scope of
        // its own closed struct
        OwnScope,

        // A [GpuKernel] or [GpuDeviceFunction] method, whose body the managed path copies and scopes
        Copied,

        // Any other member, which runs as written inside the scope of its caller
        CallerScope
    }

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(CuriusDiagnostics.TypeKeyedSharedMemoryUseOutsideScope);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        // [WHY] Gated per compilation: the struct walk asks the semantic model about every name and member access, and
        // a compilation without a generic struct that declares SharedMemory<T> has no use to report
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CpuBarrierModels.Read(start.Options.AnalyzerConfigOptionsProvider.GlobalOptions).BuildsCpuPaths ||
                !HasScopeStruct(start.Compilation, start.CancellationToken))
            {
                return;
            }

            start.RegisterSyntaxNodeAction(AnalyzeStruct, SyntaxKind.StructDeclaration,
                SyntaxKind.RecordStructDeclaration);
            start.RegisterSyntaxNodeAction(AnalyzeMixedClosedStructs, SyntaxKind.SimpleAssignmentExpression,
                SyntaxKind.ObjectCreationExpression, SyntaxKind.ImplicitObjectCreationExpression,
                SyntaxKind.WithExpression);
            start.RegisterSyntaxNodeAction(AnalyzeUnwrappableUse, SyntaxKind.SimpleMemberAccessExpression,
                SyntaxKind.ElementAccessExpression, SyntaxKind.MemberBindingExpression,
                SyntaxKind.ElementBindingExpression);
            start.RegisterOperationAction(AnalyzeOperatorCalls, OperationKind.Conversion, OperationKind.Unary,
                OperationKind.Binary, OperationKind.CompoundAssignment, OperationKind.Loop,
                OperationKind.CollectionExpression);
        });
    }

    // Whether a struct declared in the compilation is generic, or nested in a generic type, and declares
    // SharedMemory<T> (ManagedTypeKeyedMembers.DeclaresSharedMemoryInStruct): only its members need a scope
    private static bool HasScopeStruct(Compilation compilation, CancellationToken cancellationToken)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            var root = tree.GetRoot(cancellationToken);
            foreach (var node in root.DescendantNodes(static n =>
                         n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax))
            {
                if (node is TypeDeclarationSyntax typeDecl &&
                    typeDecl.Kind() is SyntaxKind.StructDeclaration or SyntaxKind.RecordStructDeclaration &&
                    IsGenericOrInGeneric(typeDecl) &&
                    compilation.GetCachedSemanticModel(tree).GetDeclaredSymbol(typeDecl, cancellationToken) is
                        { } symbol &&
                    ManagedTypeKeyedMembers.DeclaresSharedMemoryInStruct(symbol, compilation))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsGenericOrInGeneric(TypeDeclarationSyntax typeDecl)
    {
        for (SyntaxNode? node = typeDecl; node is not null; node = node.Parent)
        {
            if (node is TypeDeclarationSyntax { TypeParameterList: not null })
            {
                return true;
            }
        }

        return false;
    }

    private static void AnalyzeStruct(SyntaxNodeAnalysisContext context)
    {
        var typeDecl = (TypeDeclarationSyntax)context.Node;
        var model = context.SemanticModel;
        if (model.GetDeclaredSymbol(typeDecl, context.CancellationToken) is not { } self)
        {
            return;
        }

        foreach (var member in typeDecl.Members)
        {
            if (member is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
            {
                continue;
            }

            var kind = Classify(member, model, context.CancellationToken);
            foreach (var node in member.DescendantNodes(static n => n is not AttributeListSyntax))
            {
                if (node is ExpressionSyntax use)
                {
                    AnalyzeUse(context, use, member, kind, self);
                }
            }
        }
    }

    private static void AnalyzeUse(SyntaxNodeAnalysisContext context, ExpressionSyntax use,
        MemberDeclarationSyntax member, MemberKind kind, INamedTypeSymbol self)
    {
        var model = context.SemanticModel;
        if (kind != MemberKind.Copied && use is SimpleNameSyntax name)
        {
            AnalyzeCall(context, name, member, kind, self);
        }

        if (use is IdentifierNameSyntax identifier)
        {
            // The managed copy wraps a use with a receiver; a member named alone has none to wrap
            if (IsBareMemberUse(identifier) &&
                model.GetSymbol(identifier, context.CancellationToken) is IPropertySymbol property &&
                ManagedTypeKeyedMembers.GetScopeStruct(property, model.Compilation) is { } closedStruct &&
                !IsInOwnScope(kind, closedStruct, self) &&
                !NameofOperator.Encloses(identifier, model))
            {
                Report(context, identifier, $"use of '{property.Name}'", closedStruct, kind == MemberKind.Copied
                    ? "a member named without 'this.' in a device function of the struct is not given a scope"
                    : GetCallerScopeReason(member, model, context.CancellationToken));
            }

            return;
        }

        // The copied bodies are scoped by the managed rewrite; an expression that runs members of two closed structs
        // has no scope anywhere (AnalyzeMixedClosedStructs). FindScopeStruct leaves out the operand of nameof, which
        // runs nothing
        if (kind == MemberKind.Copied ||
            ManagedTypeKeyedMembers.FindScopeStruct(use, model) is not { } scopeStruct ||
            IsInOwnScope(kind, scopeStruct, self))
        {
            return;
        }

        var label = ManagedTypeKeyedMembers.GetUsedProperty(use, model) is { } used
            ? $"use of '{used.Name}'"
            : DescribeExpression(use);
        Report(context, use, label, scopeStruct, GetCallerScopeReason(member, model, context.CancellationToken));
    }

    // A member that is not copied calls the device function as the user wrote it, not the copy that opens the scopes
    private static void AnalyzeCall(SyntaxNodeAnalysisContext context, SimpleNameSyntax name,
        MemberDeclarationSyntax member, MemberKind kind, INamedTypeSymbol self)
    {
        var model = context.SemanticModel;
        if (model.GetSymbol(name, context.CancellationToken) is not IMethodSymbol called ||
            !called.HasDeviceFunctionAttribute() ||
            NameofOperator.Encloses(name, model) ||
            TypeKeyedUnscopedCalls.FindStruct(called, kind == MemberKind.OwnScope ? self : null, model.Compilation)
                is not { } reached)
        {
            return;
        }

        var caller = GetMemberSymbol(member, model, context.CancellationToken)?.Name ?? "the member";
        Report(context, name, $"call of '{called.Name}'", reached,
            $"'{caller}' calls the function as written, not the managed copy of it that enters the scope");
    }

    private static string DescribeExpression(ExpressionSyntax expression) => expression switch
    {
        AssignmentExpressionSyntax => "deconstruction",
        WithExpressionSyntax => "'with' expression",
        _ => "creation"
    };

    // An expression that runs members of two closed structs stays without a scope (ManagedTypeKeyedMembers)
    private static void AnalyzeMixedClosedStructs(SyntaxNodeAnalysisContext context)
    {
        var expression = (ExpressionSyntax)context.Node;
        if (!ManagedTypeKeyedMembers.MixesClosedStructs(expression, context.SemanticModel, out var first,
                out var other) ||
            !IsInDeviceBody(expression, context.SemanticModel, context.CancellationToken))
        {
            return;
        }

        Report(context, expression, DescribeExpression(expression), first,
            $"it also writes a member of '{other.GetFullyQualifiedCsharpName()}', " +
            "and one scope serves one closed type");
    }

    // A property that returns a pointer by reference: no call can take it (ManagedTypeKeyedMembers.HasNoWrap)
    private static void AnalyzeUnwrappableUse(SyntaxNodeAnalysisContext context)
    {
        var use = (ExpressionSyntax)context.Node;
        var model = context.SemanticModel;
        if (model.GetSymbol(use, context.CancellationToken) is not IPropertySymbol property ||
            !ManagedTypeKeyedMembers.HasNoWrap(property) ||
            ManagedTypeKeyedMembers.GetScopeStruct(property, model.Compilation) is not { } closedStruct ||
            SymbolEqualityComparer.Default.Equals(context.ContainingSymbol?.ContainingType, closedStruct) ||
            NameofOperator.Encloses(use, model) ||
            !IsInDeviceBody(use, model, context.CancellationToken))
        {
            return;
        }

        Report(context, use, $"use of '{property.Name}'", closedStruct,
            "it returns a pointer by reference, which managed execution cannot pass through a scope");
    }

    // A conversion or a truth test that C# runs on an operation. In a body that the managed path copies it is reported
    // when the rewrite cannot pass it through a scope; in any other member of a struct, unless it is the member of the
    // same closed struct that runs in the scope (a conversion, a truth operator, an accessor, a constructor)
    private static void AnalyzeOperatorCalls(OperationAnalysisContext context)
    {
        var calls = ImmutableArray.CreateBuilder<OperatorCall>();
        FindOperatorCalls(context.Operation, context.Compilation, calls);
        if (calls.Count == 0)
        {
            return;
        }

        var syntax = context.Operation.Syntax;
        var model = context.Operation.SemanticModel;
        if (model is null || syntax.FirstAncestorOrSelf<MemberDeclarationSyntax>() is not { } member ||
            NameofOperator.Encloses(syntax, model) ||
            !IsInDeviceBody(syntax, model, context.CancellationToken))
        {
            return;
        }

        var kind = Classify(member, model, context.CancellationToken);
        var self = model.GetDeclaredSymbol(member, context.CancellationToken)?.ContainingType;
        foreach (var call in calls)
        {
            if (ManagedTypeKeyedMembers.AsOperatorScopeStruct(call.Method, context.Compilation) is not { } closedStruct)
            {
                continue;
            }

            if (kind == MemberKind.Copied)
            {
                if (!call.HasExpression || !IsWrapped(syntax, closedStruct, model))
                {
                    context.ReportDiagnostic(CuriusDiagnostics.TypeKeyedSharedMemoryUseOutsideScope, syntax,
                        call.Label, closedStruct.GetFullyQualifiedCsharpName(), call.Reason);
                }
            }
            else if (self is null || !IsInOwnScope(kind, closedStruct, self))
            {
                context.ReportDiagnostic(CuriusDiagnostics.TypeKeyedSharedMemoryUseOutsideScope, syntax, call.Label,
                    closedStruct.GetFullyQualifiedCsharpName(),
                    GetCallerScopeReason(member, model, context.CancellationToken));
            }
        }
    }

    // Whether the managed copy wraps the conversion or the truth test that C# runs on syntax in the scope of
    // closedStruct
    private static bool IsWrapped(SyntaxNode syntax, INamedTypeSymbol closedStruct, SemanticModel model)
    {
        if (syntax is not ExpressionSyntax expression)
        {
            return false;
        }

        var scopes = ImmutableArray.CreateBuilder<TypeKeyedOperator>();
        ManagedTypeKeyedMembers.FindOperatorScopes(expression, model, scopes);
        return scopes
            .AsStackEnumerable()
            .Any(closedStruct, static (scope, expected) => SymbolEqualityComparer.Default.Equals(scope.Struct, expected));
    }

    private const string NoExpressionReason =
        "this conversion has no expression of its own, so managed execution cannot pass it through a scope";

    // The conversions and the truth tests that C# runs for operation, and whether each is a call on an expression
    // (the rewrite wraps it) or has no expression of its own
    private static void FindOperatorCalls(IOperation operation, Compilation compilation,
        ImmutableArray<OperatorCall>.Builder calls)
    {
        switch (operation)
        {
            case IConversionOperation { OperatorMethod: { } conversion }:
                calls.Add(new OperatorCall(conversion, true, "conversion",
                    "managed execution cannot pass a ref struct through a scope"));
                break;
            case IUnaryOperation { OperatorKind: UnaryOperatorKind.True, IsImplicit: true, OperatorMethod: { } test }:
                calls.Add(new OperatorCall(test, true, "truth test",
                    "managed execution cannot pass a ref struct through a scope"));
                break;
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr }
                binary when OperatorMacroSyntax.FindTest(binary) is { } leftTest:
                calls.Add(new OperatorCall(leftTest, false, "truth test",
                    "the test of the left operand has no expression of its own, so managed execution cannot pass " +
                    "it through a scope"));
                break;
            case ICompoundAssignmentOperation compound:
                AddConversion(compound.InConversion.MethodSymbol, calls);
                AddConversion(compound.OutConversion.MethodSymbol, calls);
                break;
            case IForEachLoopOperation { Syntax: CommonForEachStatementSyntax statement } forEach:
                var info = forEach.SemanticModel?.GetForEachStatementInfo(statement);
                if (info is { } elements)
                {
                    AddConversion(elements.ElementConversion.MethodSymbol, calls);
                    AddConversion(elements.CurrentConversion.MethodSymbol, calls);
                }

                break;
            case ICollectionExpressionOperation collection:
                // The items of a spread element are converted to the element type of the collection (an array, a span
                // or a list), or to the parameter of the Add of a struct
                foreach (var element in collection.Elements)
                {
                    if (element is ISpreadOperation spread)
                    {
                        AddConversion(spread.ElementConversion.MethodSymbol, calls);
                    }
                }

                foreach (var call in ImplicitAddCalls.Of(collection, compilation))
                {
                    AddConversion(call.ItemConversion, calls);
                }

                break;
        }
    }

    private static void AddConversion(IMethodSymbol? conversion, ImmutableArray<OperatorCall>.Builder calls)
    {
        if (conversion is not null && !calls.AsStackEnumerable().Any(conversion,
                static (call, method) => SymbolEqualityComparer.Default.Equals(call.Method, method)))
        {
            calls.Add(new OperatorCall(conversion, false, "conversion", NoExpressionReason));
        }
    }

    private readonly record struct OperatorCall(IMethodSymbol Method, bool HasExpression, string Label, string Reason);

    private static void Report(SyntaxNodeAnalysisContext context, ExpressionSyntax use, string label,
        INamedTypeSymbol closedStruct, string reason) =>
        context.ReportDiagnostic(CuriusDiagnostics.TypeKeyedSharedMemoryUseOutsideScope, use, label,
            closedStruct.GetFullyQualifiedCsharpName(), reason);

    private static string GetCallerScopeReason(MemberDeclarationSyntax member, SemanticModel model,
        CancellationToken cancellationToken)
    {
        var name = GetMemberSymbol(member, model, cancellationToken)?.Name ?? "the member";
        return $"'{name}' runs as written there, inside the scope of whatever called it";
    }

    // Only an accessor or a constructor of the same closed struct runs inside its scope
    private static bool IsInOwnScope(MemberKind kind, INamedTypeSymbol closedStruct, INamedTypeSymbol self) =>
        kind == MemberKind.OwnScope && SymbolEqualityComparer.Default.Equals(closedStruct, self);

    private static MemberKind Classify(MemberDeclarationSyntax member, SemanticModel model,
        CancellationToken cancellationToken) =>
        member switch
        {
            BasePropertyDeclarationSyntax => MemberKind.OwnScope,
            ConversionOperatorDeclarationSyntax => MemberKind.OwnScope,
            OperatorDeclarationSyntax { OperatorToken.RawKind: (int)SyntaxKind.TrueKeyword or
                (int)SyntaxKind.FalseKeyword } => MemberKind.OwnScope,
            ConstructorDeclarationSyntax constructor when !constructor.Modifiers.Any(SyntaxKind.StaticKeyword) =>
                MemberKind.OwnScope,
            // A field initializer runs in a constructor
            FieldDeclarationSyntax field when !field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                                              !field.Modifiers.Any(SyntaxKind.ConstKeyword) => MemberKind.OwnScope,
            MethodDeclarationSyntax method
                when model.GetDeclaredSymbol(method, cancellationToken) is { } symbol && IsCopied(symbol) =>
                MemberKind.Copied,
            _ => MemberKind.CallerScope
        };

    private static bool IsCopied(IMethodSymbol method) =>
        method.HasDeviceFunctionAttribute() || method.HasAttribute(KnownAttributes.GpuKernel);

    private static ISymbol? GetMemberSymbol(MemberDeclarationSyntax member, SemanticModel model,
        CancellationToken cancellationToken) =>
        member is BaseFieldDeclarationSyntax { Declaration.Variables: [var variable, ..] }
            ? model.GetDeclaredSymbol(variable, cancellationToken)
            : model.GetDeclaredSymbol(member, cancellationToken);

    // A name that stands for a member of the type around it: not the name after a dot and not a member initializer
    // (AnalyzeUse leaves out the operand of nameof, which takes the semantic model)
    private static bool IsBareMemberUse(IdentifierNameSyntax identifier) =>
        identifier.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Name == identifier => false,
            MemberBindingExpressionSyntax or NameColonSyntax or NameEqualsSyntax or QualifiedNameSyntax => false,
            AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment
                when assignment.Left == identifier => false,
            _ => true
        };

    // A kernel or a device function body that the managed path copies, or a member of a struct
    private static bool IsInDeviceBody(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case MethodDeclarationSyntax method
                    when model.GetDeclaredSymbol(method, cancellationToken) is { } symbol && IsCopied(symbol):
                    return true;
                case StructDeclarationSyntax:
                case RecordDeclarationSyntax record when record.IsKind(SyntaxKind.RecordStructDeclaration):
                    return true;
                case BaseTypeDeclarationSyntax:
                    return false;
            }
        }

        return false;
    }
}
