#nullable enable
using System;
using System.Linq;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Interop;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// The ways to build the array argument of a <c>Launch{Kernel}Ptr</c> launcher: each carries the length the kernel sees,
/// and a raw pointer, which has none, does not convert (#720).
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class GSharpArrayProxyTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Constructor_KeepsTheAddressAndTheLength()
    {
        var proxy = new GSharpArrayProxy(new IntPtr(0x1000), 8);

        Assert.Equal(new IntPtr(0x1000), proxy.Data);
        Assert.Equal(8, proxy.Length);
        Assert.Equal(0, proxy.Flags);
    }

    // A Memory<T>? kernel argument goes to the device as System_Nullable<GSharpArray<T>> (bool HasValue, then the array
    // at byte 8, 24 bytes): the launchers pass a Nullable<GSharpArrayProxy> as it is, so its layout must be that one
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public unsafe void NullableProxy_HasTheLayoutOfTheDeviceNullable()
    {
        GSharpArrayProxy? value = new GSharpArrayProxy(new IntPtr(0x1000), 3);
        byte* bytes = (byte*)&value;

        Assert.Equal(24, sizeof(GSharpArrayProxy?));
        Assert.Equal(1, bytes[0]);
        Assert.Equal(new IntPtr(0x1000), *(IntPtr*)(bytes + 8));
        Assert.Equal(3, *(int*)(bytes + 16));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Constructor_ANullArrayOfNoElementsIsTheDefault()
    {
        Assert.Equal(default, new GSharpArrayProxy(IntPtr.Zero, 0));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Constructor_RejectsANegativeLength()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new GSharpArrayProxy(new IntPtr(0x1000), -1));
        Assert.Equal("length", error.ParamName);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Constructor_RejectsANullArrayWithElements()
    {
        var error = Assert.Throws<ArgumentException>(() => new GSharpArrayProxy(IntPtr.Zero, 3));
        Assert.Equal("length", error.ParamName);
    }

    // As a kernel argument an empty buffer is an empty array, not a null one, with an address of its own: two empty
    // buffers are two arrays, and one buffer gives the same address every time, as its device pointer
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GpuBufferToProxy_AnEmptyBufferIsAnEmptyArrayOfItsOwn()
    {
        using var buffer = new GpuBuffer<int>(0);
        using var other = new GpuBuffer<int>(0);

        var proxy = buffer.ToProxy();

        Assert.NotEqual(IntPtr.Zero, proxy.Data);
        Assert.Equal(0, proxy.Length);
        Assert.Equal(buffer.DevicePointer, proxy.Data);
        Assert.Equal(proxy, buffer.ToProxy());
        Assert.NotEqual(proxy.Data, other.ToProxy().Data);
        Assert.NotEqual(GSharpArrayProxy.EmptyArrayData, proxy.Data);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void GpuBufferToProxy_RejectsADisposedBuffer()
    {
        var buffer = new GpuBuffer<int>(0);
        buffer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => buffer.ToProxy());
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GpuBufferConversion_NullIsANullArray()
    {
        GpuBuffer<int>? buffer = null;

        GSharpArrayProxy proxy = buffer;

        Assert.Equal(default, proxy);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void IntPtr_DoesNotConvertToAProxy()
    {
        var (_, tree, _) = RoslynTestUtility.GetTestCaseContext("Runtime/ArrayProxyConversionCases.cs");
        var runtime = MetadataReference.CreateFromFile(typeof(GSharpArrayProxy).Assembly.Location);
        var compilation = CSharpCompilation.Create(
            "ArrayProxyConversionCases",
            [tree],
            RoslynTestUtility.BaseReferences.Append(runtime),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        var errors = compilation.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToList();

        Assert.Equal(2, errors.Count);
        Assert.All(errors, static e => Assert.Equal("CS0029", e.Id));
    }

    // The launchers check each proxy argument with ThrowIfInvalid: the null array, an empty array and an array pass
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0L, 0)]
    [InlineData(256L, 0)]
    [InlineData(0x1000L, 8)]
    public void ThrowIfInvalid_ProxyOfAnArrayOrNoArray_DoesNotThrow(long data, int length)
    {
        var proxy = new GSharpArrayProxy { Data = new IntPtr(data), Length = length };

        Assert.Null(Record.Exception(() => GSharpArrayProxy.ThrowIfInvalid(proxy, "values")));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0L, -1)]
    [InlineData(0x1000L, -1)]
    [InlineData(0x1000L, int.MinValue)]
    public void ThrowIfInvalid_NegativeLength_ThrowsWithTheNameAndTheLength(long data, int length)
    {
        var proxy = new GSharpArrayProxy { Data = new IntPtr(data), Length = length };

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => GSharpArrayProxy.ThrowIfInvalid(proxy, "values"));
        Assert.Equal("values", error.ParamName);
        Assert.Equal(length, error.ActualValue);
        Assert.StartsWith("The array length must not be negative.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ThrowIfInvalid_NoDataAndALength_ThrowsWithTheName()
    {
        var proxy = new GSharpArrayProxy { Data = IntPtr.Zero, Length = 3 };

        var error = Assert.Throws<ArgumentException>(() => GSharpArrayProxy.ThrowIfInvalid(proxy, "extra"));
        Assert.IsNotType<ArgumentOutOfRangeException>(error);
        Assert.Equal("extra", error.ParamName);
        Assert.StartsWith(
            "A null array has no elements, so its length must be 0.", error.Message, StringComparison.Ordinal);
    }
}
