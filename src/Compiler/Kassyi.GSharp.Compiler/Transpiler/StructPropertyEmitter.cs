using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Emits the accessors of a struct property (<see cref="StructAbiMembers.HasAccessorFunctions"/>) as getter and setter
/// member functions under the C++ name of the property, from its <see cref="StructPropertyPlan"/>.
/// </summary>
internal static class StructPropertyEmitter
{
    /// <summary>Writes the getter and the setter of <paramref name="property"/> that its plan has.</summary>
    /// <remarks>
    /// <paramref name="placement"/> <see cref="StructBodyPlacement.Declaration"/> writes only the declarations, inside
    /// the struct, and <see cref="StructBodyPlacement.Definition"/> the definitions outside it
    /// (<c>__device__ inline T S::name() const { ... }</c>), for the structs of a cycle.
    /// </remarks>
    public static void WriteAccessors(IPropertySymbol property, ref TranspileContext context,
        StructBodyPlacement placement = StructBodyPlacement.Inline)
    {
        var plan = StructPropertyPlanner.Plan(property, context.Query.SemanticModel.Compilation);
        WriteGetter(property, plan, placement, ref context);
        WriteSetter(property, plan, placement, ref context);
    }

    // __device__ inline <type> <property name>() [const] { <getter body> }
    // [WHY] The getter keeps the C++ name of the property (CppNameResolver), so the implicit `A` and `Sum` in a getter
    // body resolve to the members of the struct, and a read elsewhere only appends the call
    // (PropertyAccessorCall). A getter that may change its struct is not const (#610); C# calls it on a copy of a
    // readonly receiver, which the call writes (PropertyAccessorCall.PlanCopyType).
    private static void WriteGetter(IPropertySymbol property, in StructPropertyPlan plan, StructBodyPlacement placement,
        ref TranspileContext context)
    {
        if (plan.Getter.Body == PropertyAccessorBody.None)
        {
            return;
        }

        context.Emitter.Writer.Append("__device__ inline ");
        CppTypeWriter.AppendReadOnlyBefore(context.Emitter.Writer, property.ReturnsByRefReadonly, property.Type);
        context.Emitter.Dialect.AppendType(ref context, property.Type);
        CppTypeWriter.AppendReadOnlyAfter(context.Emitter.Writer, property.ReturnsByRefReadonly, property.Type);

        // [WHY] A ref-returning getter hands out the location itself, so a write through it (holder.Current += 1) is an
        // ordinary C++ write to the returned reference and there is no setter
        context.Emitter.Writer.AppendIf(property.ReturnsByRef || property.ReturnsByRefReadonly, "&");
        context.Emitter.Writer.Append(' ');
        AppendQualifier(property, placement, ref context);
        context.Emitter.Writer
            .AppendCppName(CppNameResolver.Resolve(property, property.Name, context.Emitter.Dialect))
            .Append(plan.IsConstGetter ? "() const" : "()");
        if (placement == StructBodyPlacement.Declaration)
        {
            context.Emitter.Writer.AppendLine(";");
            return;
        }

        context.Emitter.Writer.Append(' ');

        if (plan.Getter.Body == PropertyAccessorBody.ReadsBackingField)
        {
            WriteBackingFieldLoad(property, ref context);
        }
        else
        {
            TranspileWrittenBody(plan.Getter, property.GetMethod, isVoidExpression: false, ref context);
        }
    }

    // The check of a function that can call itself (RecursionStackCheck): the accessor, the place of its declaration
    // (the accessor, or the property or indexer of an expression body) and the token that names it
    private static RecursionStackCheck.Entry? FindStackCheck(in PropertyAccessorPlan accessor,
        IMethodSymbol? accessorSymbol)
    {
        if (accessorSymbol is null || (accessor.Block?.Parent ?? accessor.Expression?.Parent?.Parent) is not { } owner)
        {
            return null;
        }

        var identifier = owner switch
        {
            AccessorDeclarationSyntax declaration => declaration.Keyword,
            PropertyDeclarationSyntax property => property.Identifier,
            IndexerDeclarationSyntax indexer => indexer.ThisKeyword,
            _ => owner.GetFirstToken()
        };
        return new RecursionStackCheck.Entry(accessorSymbol, owner, identifier);
    }

    // <struct>:: before the name of an accessor defined outside the struct
    private static void AppendQualifier(IPropertySymbol property, StructBodyPlacement placement,
        ref TranspileContext context)
    {
        if (placement == StructBodyPlacement.Definition)
        {
            context.Emitter.Writer.AppendFullyQualifiedCppName(property.ContainingType).Append("::");
        }
    }

    // { return <backing field>; }
    private static void WriteBackingFieldLoad(IPropertySymbol property, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Writer.Append("return ")
                .AppendCppName(CppNameResolver.ResolveBackingField(property))
                .AppendLine(";");
        }
    }

    // __device__ inline void <property name>(<type> <value parameter>) { <setter body> }
    // [WHY] The setter overloads the C++ name of the property with one parameter, so assignments and object / `with`
    // initializers call it by appending `(<rhs>)` after the member name (PropertyAccessorCall).
    private static void WriteSetter(IPropertySymbol property, in StructPropertyPlan plan, StructBodyPlacement placement,
        ref TranspileContext context)
    {
        if (plan.Setter.Body == PropertyAccessorBody.None || plan.ValueParameter is not { } valueParameter)
        {
            return;
        }

        context.Emitter.Writer.Append("__device__ inline void ");
        AppendQualifier(property, placement, ref context);
        context.Emitter.Writer
            .AppendCppName(CppNameResolver.Resolve(property, property.Name, context.Emitter.Dialect));
        using (context.Emitter.Writer.Parentheses())
        {
            context.Emitter.Dialect.AppendType(ref context, property.Type);
            context.Emitter.Writer.Append(' ');
            CppNameResolver.AppendSymbolName(valueParameter, ref context);
        }

        if (placement == StructBodyPlacement.Declaration)
        {
            context.Emitter.Writer.AppendLine(";");
            return;
        }

        context.Emitter.Writer.Append(' ');
        if (plan.Setter.Body == PropertyAccessorBody.WritesBackingField)
        {
            WriteBackingFieldStore(property, valueParameter, ref context);
        }
        else
        {
            TranspileWrittenBody(plan.Setter, property.SetMethod, isVoidExpression: true, ref context);
        }
    }

    // { <backing field> = <value parameter>; }
    private static void WriteBackingFieldStore(IPropertySymbol property, IParameterSymbol valueParameter,
        ref TranspileContext context)
    {
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Writer.AppendCppName(CppNameResolver.ResolveBackingField(property)).Append(" = ");
            CppNameResolver.AppendSymbolName(valueParameter, ref context);
            context.Emitter.Writer.AppendLine(";");
        }
    }

    private static void TranspileWrittenBody(in PropertyAccessorPlan accessor, IMethodSymbol? accessorSymbol,
        bool isVoidExpression, ref TranspileContext context)
    {
        // A written body always carries its tree (PropertyAccessorPlan.Written)
        var syntaxTree = accessor.SyntaxTree ??
                         throw new InvalidOperationException("A written accessor body has no syntax tree.");

        // [WHY] The struct may be declared in another file than the kernel, so its body is bound with a model of its
        // own tree.
        var saved = SemanticModelSwitch.Enter(ref context, syntaxTree);
        try
        {
            LambdaTranspilerHelper.TranspileLambdaBody(
                ref context,
                accessor.Block,
                accessor.Expression,
                isVoidExpression,
                FindStackCheck(accessor, accessorSymbol)
            );
        }
        finally
        {
            saved.Restore(ref context);
        }
    }
}
