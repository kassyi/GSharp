#nullable enable
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Sequencing;
using Kassyi.GSharp.Compiler.Ir.Statements;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>A body of the operator cases with the names of its variables, and the writer that spells it.</summary>
internal sealed class IrCppSpellingScene(Compilation compilation, IrBody body)
{
    /// <summary>The body of <paramref name="name"/> in <paramref name="testCase"/>, decided for the route.</summary>
    public static IrCppSpellingScene Create(string testCase, string type, string name, CppBodyProfile profile)
    {
        var compilation = IrTestCases.Compile(testCase);
        var method = IrTestCases.FindMethod(compilation, type, name);
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var classified = front.Classified ?? throw new InvalidOperationException("Expected classified IR.");
        var context = IrDecisionTestContext.Create(compilation, classified, profile.Dialect);
        var decided = IrDecisions.Decide(classified, context);
        var sequenced = IrSequencer.Sequence(decided, new IrSequenceContext(context));
        return new IrCppSpellingScene(compilation, new IrBody(front, profile, decided, sequenced, context));
    }

    /// <summary>Every node of the body, in pre-order.</summary>
    public IEnumerable<IrNode> Nodes => IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body);

    /// <summary>The C++ names of the variables of the body.</summary>
    public IrCppNames Names { get; } = IrCppNames.Create(body, new TranspilerCppNameSource());

    /// <summary>The C++ name of the parameter or local named <paramref name="name"/>.</summary>
    public string Name(string name) =>
        Names[IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body)
            .OfType<IrLocalDeclaration>()
            .Select(static declaration => declaration.Variable)
            .Concat(body.Sequenced.Parameters)
            .First(variable => variable.Name == name)];

    /// <summary>The first node of type <typeparamref name="T"/> that satisfies <paramref name="where"/>.</summary>
    public T First<T>(Func<T, bool>? where = null) where T : IrNode =>
        IrNodeChildren.DescendantsAndSelf(body.Sequenced.Body)
            .OfType<T>()
            .First(node => where is null || where(node));

    /// <summary>The text the writer gives <paramref name="expression"/>, with no error site table.</summary>
    public string Spell(IrExpression expression) => Run((IrCppContext context) =>
        IrCppExpressionWriter.Write(expression, in context));

    /// <summary>The text of <paramref name="operand"/> written as an operand converted to <paramref name="type"/>.</summary>
    public string SpellOperand(IrExpression operand, bool converts, ITypeSymbol type) =>
        Run((IrCppContext context) => IrCppOperand.Write(operand, converts, type, in context));

    private delegate void Writing(IrCppContext context);

    private string Run(Writing write)
    {
        using var environment = new RecordingCppEnvironment(body.Profile);
        var outputs = new IrEmissionOutputs(compilation, "Method", null, [],
            ImmutableArray.CreateBuilder<INamedTypeSymbol>(), ImmutableArray.CreateBuilder<IMethodSymbol>());
        write(new IrCppContext(environment, Names, outputs, body, IrCppReturnForm.DeviceFunction));
        return environment.Text;
    }
}
