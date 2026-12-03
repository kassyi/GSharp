#nullable enable
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Compiler.Layout;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Xunit;
using static Kassyi.GSharp.Tests.Shared.Layout.TypeLayoutTestHelper;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// nvcc does not lower the alignment of a CUDA vector type (<c>__align__</c>) under <c>#pragma pack</c>, nor that of a
/// struct that holds one; the CLR does. The device layout keeps the alignment (<see cref="TypeLayout.PackFloor"/>) and
/// the host layout lowers it, so the two differ and the struct is converted when it crosses.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class PackedVectorLayoutTests
{
    private const string Pack1 =
        "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]";

    private const string Pack2 =
        "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 2)]";

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetStructLayout_PackOneWithVector2_KeepsEightByteAlignmentOnCuda()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            Pack1 + " public struct P { public byte A; public Kassyi.GSharp.Core.Float2 V; public int B; }");
        var structType = GetType(compilation, "P");

        var cuda = TypeLayoutCalculator.GetStructLayout(structType, s_cudaDialect);
        var cpu = TypeLayoutCalculator.GetStructLayout(structType, s_cpuDialect);

        Assert.Equal(
            (24, 8, 8, 16),
            (cuda.Device.Size, cuda.Device.Alignment, cuda.DeviceFields[1].Offset, cuda.DeviceFields[2].Offset));
        Assert.Equal((13, 1, 9), (cpu.Device.Size, cpu.DeviceFields[1].Offset, cpu.DeviceFields[2].Offset));
        Assert.Equal((13, 1, 9), (cuda.Host.Size, cuda.Host.Fields[1].Offset, cuda.Host.Fields[2].Offset));
        Assert.Equal(TransferClass.Convert, cuda.Transfer);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetStructLayout_PackOneHoldingVectorStruct_KeepsInnerAlignment()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            "public struct Inner { public Kassyi.GSharp.Core.Float2 V; } " +
            Pack1 + " public struct P { public byte A; public Inner N; public int B; }");

        var cuda = TypeLayoutCalculator.GetStructLayout(GetType(compilation, "P"), s_cudaDialect);

        Assert.Equal((24, 8, 16), (cuda.Device.Size, cuda.DeviceFields[1].Offset, cuda.DeviceFields[2].Offset));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetStructLayout_PackTwoNullableFloat4_KeepsValueAlignment()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            Pack2 + " public struct P { public byte A; public Kassyi.GSharp.Core.Float4? V; }");

        var cuda = TypeLayoutCalculator.GetStructLayout(GetType(compilation, "P"), s_cudaDialect);

        Assert.Equal((48, 16, 16), (cuda.Device.Size, cuda.Device.Alignment, cuda.DeviceFields[1].Offset));
    }

    // A three-component vector has its element's alignment, so Pack lowers it as before
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetStructLayout_PackOneWithFloat3_LowersTheAlignment()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            Pack1 + " public struct P { public byte A; public Kassyi.GSharp.Core.Float3 V; }");

        var cuda = TypeLayoutCalculator.GetStructLayout(GetType(compilation, "P"), s_cudaDialect);

        Assert.Equal((13, 1, 1), (cuda.Device.Size, cuda.Device.Alignment, cuda.DeviceFields[1].Offset));
    }

    // The alignments are those of vector_types.h: float2, int2 and uint2 8; float4, int4 and uint4 16; double2 16;
    // longlong2 and ulonglong2 16; double4, longlong4 and ulonglong4 16 (__builtin_align__(16)); the three-component
    // types keep the alignment of their element and Pack lowers them (floor 1). The expected values are written out so
    // that a wrong mapping cannot make the test agree with itself
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Kassyi.GSharp.Core.Float2", 8, 8)]
    [InlineData("Kassyi.GSharp.Core.Float3", 4, 1)]
    [InlineData("Kassyi.GSharp.Core.Float4", 16, 16)]
    [InlineData("Kassyi.GSharp.Core.Int2", 8, 8)]
    [InlineData("Kassyi.GSharp.Core.Int3", 4, 1)]
    [InlineData("Kassyi.GSharp.Core.Int4", 16, 16)]
    [InlineData("Kassyi.GSharp.Core.UInt2", 8, 8)]
    [InlineData("Kassyi.GSharp.Core.UInt3", 4, 1)]
    [InlineData("Kassyi.GSharp.Core.UInt4", 16, 16)]
    [InlineData("Kassyi.GSharp.Core.Double2", 16, 16)]
    [InlineData("Kassyi.GSharp.Core.Double3", 8, 1)]
    [InlineData("Kassyi.GSharp.Core.Double4", 16, 16)]
    [InlineData("Kassyi.GSharp.Core.Long2", 16, 16)]
    [InlineData("Kassyi.GSharp.Core.Long3", 8, 1)]
    [InlineData("Kassyi.GSharp.Core.Long4", 16, 16)]
    [InlineData("Kassyi.GSharp.Core.ULong2", 16, 16)]
    [InlineData("Kassyi.GSharp.Core.ULong3", 8, 1)]
    [InlineData("Kassyi.GSharp.Core.ULong4", 16, 16)]
    [InlineData("System.Numerics.Vector2", 8, 8)]
    [InlineData("System.Numerics.Vector3", 4, 1)]
    [InlineData("System.Numerics.Vector4", 16, 16)]
    public void CudaDialect_VectorTypes_HaveTheAlignmentOfTheCudaHeaders(
        string typeName,
        int expectedAlignment,
        int expectedPackFloor)
    {
        var compilation = RoslynTestUtility.CreateCompilation("public struct Unused { }");
        var type = GetType(compilation, typeName);

        Assert.True(s_cudaDialect.TryGetTypeLayout(type, out var layout));

        Assert.Equal((expectedAlignment, expectedPackFloor), (layout.Alignment, layout.PackFloor));
    }

    private static INamedTypeSymbol GetType(Compilation compilation, string name) =>
        Assert.IsAssignableFrom<INamedTypeSymbol>(compilation.GetTypeByMetadataName(name));
}

public class PackedVectorTests
{
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedVectorKernel_PackOneWithFloat2_UpdatesEachField()
    {
        var data = new[]
        {
            new PackedVector { A = 1, V = new Float2(2f, 3f), B = 4 },
            new PackedVector { A = 5, V = new Float2(6f, 7f), B = 8 }
        };

        PackedVectorKernels.LaunchPackedVectorKernel(data, blockDimX: 2);

        Assert.Equal((2, 3f, 6f, 7), (data[0].A, data[0].V.X, data[0].V.Y, data[0].B));
        Assert.Equal((6, 7f, 14f, 11), (data[1].A, data[1].V.X, data[1].V.Y, data[1].B));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedNestedVectorKernel_PackOneHoldingVectorStruct_UpdatesEachField()
    {
        var data = new[]
        {
            new PackedNestedVector { A = 1, N = new VectorHolder { V = new Float2(2f, 3f) }, B = 4 }
        };

        PackedVectorKernels.LaunchPackedNestedVectorKernel(data, blockDimX: 1);

        Assert.Equal((2, 3f, 6f, 7), (data[0].A, data[0].N.V.X, data[0].N.V.Y, data[0].B));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedNullableVectorKernel_PackTwoNullableFloat4_UpdatesTheValue()
    {
        var data = new[]
        {
            new PackedNullableVector { A = 1, V = new Float4(2f, 3f, 4f, 5f) },
            new PackedNullableVector { A = 9 }
        };

        PackedVectorKernels.LaunchPackedNullableVectorKernel(data, blockDimX: 2);

        var first = data[0].V.GetValueOrDefault();
        var second = data[1].V.GetValueOrDefault();
        Assert.Equal((2, 3f, 6f, 4f, 4f), (data[0].A, first.X, first.Y, first.Z, first.W));
        Assert.Equal((10, 1f, 0f, 0f, -1f), (data[1].A, second.X, second.Y, second.Z, second.W));
    }
}
