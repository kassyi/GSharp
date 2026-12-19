using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Kassyi.Curius.Compiler;
using Kassyi.Curius.Compiler.Dialects;
using Kassyi.Curius.Compiler.Semantics;
using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Tests.Shared.Helpers;
using Mapping = (Microsoft.CodeAnalysis.IMethodSymbol Method, string CudaIntrinsicName, string CastFirstArgumentTo);

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// The <c>nuint</c> overloads of <see cref="BitOperations"/> take the mapping of the <c>ulong</c> overload on every
/// platform: <c>nint</c> and <c>nuint</c> are 64-bit in device code, whatever the platform of the host project is.
/// </summary>
public class BclIntrinsicMapBuilderTests
{
    public static TheoryData<string, Platform> NativeSizedOperations()
    {
        var data = new TheoryData<string, Platform>();
        foreach (var method in new[]
                 {
                     nameof(BitOperations.RotateLeft), nameof(BitOperations.RotateRight),
                     nameof(BitOperations.LeadingZeroCount), nameof(BitOperations.TrailingZeroCount),
                     nameof(BitOperations.Log2), nameof(BitOperations.PopCount),
                     nameof(BitOperations.IsPow2), nameof(BitOperations.RoundUpToPowerOf2)
                 })
        {
            foreach (var platform in new[] { Platform.X86, Platform.Arm, Platform.X64, Platform.AnyCpu })
            {
                data.Add(method, platform);
            }
        }

        return data;
    }

    public static TheoryData<string, Platform> SignedNativeSizedOperations()
    {
        var data = new TheoryData<string, Platform>();
        foreach (var method in new[] { nameof(BitOperations.TrailingZeroCount), nameof(BitOperations.IsPow2) })
        {
            foreach (var platform in new[] { Platform.X86, Platform.Arm, Platform.X64, Platform.AnyCpu })
            {
                data.Add(method, platform);
            }
        }

        return data;
    }

    [Theory]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(NativeSizedOperations))]
    public void NativeSizedOverload_MapsLikeTheUInt64OverloadOnEveryPlatform(string methodName, Platform platform)
    {
        var baseCompilation = RoslynTestUtility.BaseCompilation;
        var compilation = baseCompilation.WithOptions(baseCompilation.Options.WithPlatform(platform));
        var map = BclIntrinsicMapBuilder.GetOrBuildMap(compilation);

        var is32Bit = platform is Platform.X86 or Platform.Arm;
        var nativeSized = FindOverload(compilation, methodName, SpecialType.System_UIntPtr);
        var fixedSize = FindOverload(compilation, methodName, SpecialType.System_UInt64);

        Assert.True(map.TryGetValue(nativeSized, out var actual), $"{methodName}(nuint) has no mapping.");
        Assert.True(map.TryGetValue(fixedSize, out var expected), $"{methodName}({fixedSize.Parameters[0].Type}) has no mapping.");
        Assert.Equal(expected.CudaIntrinsicName, actual.CudaIntrinsicName);
        Assert.Equal("unsigned long long int", actual.CastFirstArgumentTo);
    }

    [Theory]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(SignedNativeSizedOperations))]
    public void SignedNativeSizedOverload_MapsLikeTheInt64OverloadOnEveryPlatform(string methodName, Platform platform)
    {
        var baseCompilation = RoslynTestUtility.BaseCompilation;
        var compilation = baseCompilation.WithOptions(baseCompilation.Options.WithPlatform(platform));
        var map = BclIntrinsicMapBuilder.GetOrBuildMap(compilation);

        var nativeSized = FindOverload(compilation, methodName, SpecialType.System_IntPtr);
        var fixedSize = FindOverload(compilation, methodName, SpecialType.System_Int64);

        Assert.True(map.TryGetValue(nativeSized, out var actual), $"{methodName}(nint) has no mapping.");
        Assert.True(
            map.TryGetValue(fixedSize, out var expected),
            $"{methodName}({fixedSize.Parameters[0].Type}) has no mapping.");
        Assert.Equal(expected.CudaIntrinsicName, actual.CudaIntrinsicName);
        Assert.Equal("unsigned long long int", actual.CastFirstArgumentTo);
    }

    [Theory]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(Platform.X86)]
    [InlineData(Platform.X64)]
    public void CuriusMappingTargets_AreDeclaredByThePrelude(Platform platform)
    {
        var baseCompilation = RoslynTestUtility.BaseCompilation;
        var map = BclIntrinsicMapBuilder.GetOrBuildMap(baseCompilation.WithOptions(baseCompilation.Options.WithPlatform(platform)));
        Assert.NotEmpty(map);

        var missing = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var mapping in map.Values)
        {
            var name = mapping.CudaIntrinsicName;
            if (name.StartsWith("__curius_", StringComparison.Ordinal) &&
                !DeclaresIdentifier(CuriusPreludeResources.Cpp, name) &&
                !DeclaresIdentifier(CuriusPreludeResources.Cuda, name))
            {
                missing.Add(name);
            }
        }

        Assert.True(missing.Count == 0, "No prelude declares: " + string.Join(", ", missing));
    }

    // The user's assembly maps only the overloads whose parameter types all resolve and match one by one; an attribute
    // of the same shape that is not BclIntrinsicMap maps nothing
    [Theory]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(Platform.X64)]
    [InlineData(Platform.X86)]
    public void UserAssemblyMappings_MapOnlyTheMatchingOverloads(Platform platform)
    {
        var source = RoslynTestUtility.ReadTestCase("Transpiler/BclIntrinsicMap/UserMappings.cs");
        var compilation = RoslynTestUtility.CreateCompilation(source);
        compilation = compilation.WithOptions(compilation.Options.WithPlatform(platform));
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        var map = BclIntrinsicMapBuilder.GetOrBuildMap(compilation);

        var userMappings = map
            .Where(static entry => entry.Value.CudaIntrinsicName.StartsWith("user_", StringComparison.Ordinal) ||
                                   entry.Value.CudaIntrinsicName.StartsWith("fake_", StringComparison.Ordinal))
            .Select(static entry => (Method: entry.Key, entry.Value.CudaIntrinsicName, entry.Value.CastFirstArgumentTo))
            .OrderBy(static mapping => mapping.CudaIntrinsicName, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            [
                (FindMethod(compilation, typeof(Math), nameof(Math.Abs), SpecialType.System_Double), "user_fabs", null),
                (FindMethod(compilation, typeof(Math), nameof(Math.Round), SpecialType.System_Double), "user_round", null)
            ],
            userMappings,
            s_mappingComparer);
    }

    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void BclIntrinsicTranspilerRule_OmittedOptionalParameter_EmitsDefaultAndNoDanglingComma()
    {
        var source = RoslynTestUtility.ReadTestCase("Transpiler/BclIntrinsicMap/OptionalParameterMappings.cs");
        var compilation = RoslynTestUtility.CreateCompilation(source);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        var tree = compilation.SyntaxTrees.First(static t => t.ToString().Contains("MockBclCaller", StringComparison.Ordinal));
        var model = compilation.GetSemanticModel(tree);

        var middleCallMethod = tree.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .First(static m => m.Identifier.Text == "CallWithOmittedMiddle");
        var trailingCallMethod = tree.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .First(static m => m.Identifier.Text == "CallWithOmittedTrailing");

        var failures = new List<TranspileFailure>();
        var middleCuda = MethodTranspiler.GenerateCudaSource(middleCallMethod, model, failures.Add, isDevice: false,
            new CuriusCudaDialect(), out _);
        Assert.Empty(failures);
        Assert.Contains("mock_compute(__curius_seq_0,42,__curius_seq_1)", middleCuda);

        var trailingCuda = MethodTranspiler.GenerateCudaSource(trailingCallMethod, model, failures.Add, isDevice: false,
            new CuriusCudaDialect(), out _);
        Assert.Empty(failures);
        Assert.Contains("mock_compute(__curius_seq_0,__curius_seq_1,99)", trailingCuda);
        Assert.DoesNotContain(",)", trailingCuda);
    }

    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void BclIntrinsicTranspilerRule_NoArgumentsAndTwoOmittedInParameters_PassesBothDefaults()
    {
        // No argument is written, so the call has no argument to find the call node through; the two defaults are
        // passed by in, so each is a temporary of the sequence (EvaluationOrder.SequenceCall)
        var source = RoslynTestUtility.ReadTestCase("Transpiler/BclIntrinsicMap/OmittedInParameterMappings.cs");
        var compilation = RoslynTestUtility.CreateCompilation(source);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        var tree = compilation.SyntaxTrees.First(static t => t.ToString().Contains("MockBclInCaller", StringComparison.Ordinal));
        var model = compilation.GetSemanticModel(tree);
        var method = tree.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .First(static m => m.Identifier.Text == "CallWithNoArguments");

        var failures = new List<TranspileFailure>();
        var cuda = MethodTranspiler.GenerateCudaSource(method, model, failures.Add, isDevice: false,
            new CuriusCudaDialect(), out _);
        Assert.Empty(failures);
        Assert.Contains("__curius_args{__curius_temp_address<int>(7), __curius_temp_address<int>(9)}", cuda);
        Assert.Contains("return mock_in_compute(__curius_seq_0,__curius_seq_1);", cuda);
    }

    // The same method, intrinsic and cast
    private static readonly IEqualityComparer<Mapping> s_mappingComparer = EqualityComparer<Mapping>.Create(
        static (x, y) => SymbolEqualityComparer.Default.Equals(x.Method, y.Method) &&
                         x.CudaIntrinsicName == y.CudaIntrinsicName &&
                         x.CastFirstArgumentTo == y.CastFirstArgumentTo,
        static mapping => SymbolEqualityComparer.Default.GetHashCode(mapping.Method)
    );

    private static bool DeclaresIdentifier(string source, string identifier)
    {
#pragma warning disable RS0030 // The prelude is a hand-written C++ resource with no C++ syntax tree, and a snapshot cannot state that it declares this name
        return Regex.IsMatch(source, $"(?<![A-Za-z0-9_]){Regex.Escape(identifier)}(?![A-Za-z0-9_])");
#pragma warning restore RS0030
    }

    // The overload of type.methodName whose parameter types are exactly parameterTypes
    private static IMethodSymbol FindMethod(
        Compilation compilation,
        Type type,
        string methodName,
        params SpecialType[] parameterTypes)
    {
        var containingType = compilation.GetTypeByMetadataName(type.FullName ?? type.Name)
            ?? throw new InvalidOperationException($"{type.FullName} is not referenced.");

        return containingType.GetMembers(methodName)
                   .OfType<IMethodSymbol>()
                   .SingleOrDefault(method => method.Parameters
                       .Select(static parameter => parameter.Type.SpecialType)
                       .SequenceEqual(parameterTypes)
                   ) ?? throw new InvalidOperationException(
                       $"{type.Name}.{methodName} has no overload taking {string.Join(", ", parameterTypes)}."
                   );
    }

    private static IMethodSymbol FindOverload(Compilation compilation, string methodName, SpecialType firstParameter)
    {
        var bitOperations = compilation.GetTypeByMetadataName(typeof(BitOperations).FullName ?? nameof(BitOperations))
            ?? throw new InvalidOperationException("System.Numerics.BitOperations is not referenced.");

        foreach (var member in bitOperations.GetMembers(methodName))
        {
            if (member is IMethodSymbol { Parameters: [{ Type.SpecialType: var type }, ..] } method && type == firstParameter)
            {
                return method.OriginalDefinition;
            }
        }

        throw new InvalidOperationException($"BitOperations.{methodName} has no overload taking {firstParameter}.");
    }
}
