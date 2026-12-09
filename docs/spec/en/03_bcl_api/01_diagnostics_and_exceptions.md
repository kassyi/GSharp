---
title: "7. Diagnostics and Exceptions"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "The G# compilation and execution pipelines impose strict boundaries between host CPU code and device GPU kernels. This document details how excepti..."
---

# 7. Diagnostics and Exceptions

The G# compilation and execution pipelines impose strict boundaries between host CPU code and device GPU kernels.

> [!NOTE]
> **For detailed architectural explanations:**
> To understand why standard exceptions (`throw new Exception()`) are prohibited on the GPU, how `GpuOnlyException` works, and how the G# analyzers enforce these constraints, please refer to the **[Exception Handling and Diagnostics Guide](../04_guides/03_exception_handling_guide.md)**.

---

## 7.1 Transpiler Diagnostic Codes (`GSHxxxx`)

During the build, the source generator of the `Kassyi.GSharp.Compiler` package (`GpuKernelGenerator`) and its analyzers examine your kernels and the host code that launches them. When they find syntax or types that cannot be transpiled, or host code that breaks a G# rule, they report `GSH` diagnostics (errors, warnings and, for GSH0000, information).

> [!TIP]
> For detailed Before/After code examples and remediation guidelines for each diagnostic, explore the [Diagnostics Reference Catalog](diagnostics/00_index.md).
> For language syntax constraints, refer to [1.5 Limitations](../01_language/05_limitations.md).

| Category | Representative Codes | Reference |
| :--- | :--- | :--- |
| Memory allocation, types & layouts | `GSH0001`, `GSH0002`, `GSH0004`, `GSH0064`, `GSH0078`–`GSH0081`, `GSH0091`, `GSH0112` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Kernel syntax, iterators & generics | `GSH0003`, `GSH0007`–`GSH0009`, `GSH0034`, `GSH0038`, `GSH0046`–`GSH0047`, `GSH0070`–`GSH0073`, `GSH0123`, `GSH0126` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Barriers, warp collectives & sync | `GSH0030`, `GSH0037`, `GSH0039`–`GSH0045`, `GSH0061`–`GSH0062`, `GSH0083`–`GSH0084`, `GSH0095`, `GSH0120`–`GSH0121` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Shared memory, WMMA & async copy | `GSH0013`, `GSH0063`, `GSH0069`, `GSH0074`–`GSH0077`, `GSH0116`–`GSH0117` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Resource ownership & host lifecycle | `GSH0005`, `GSH0015`, `GSH0020`–`GSH0029`, `GSH0049`–`GSH0051`, `GSH0067`–`GSH0068` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Launchers, exports & native API | `GSH0018`, `GSH0031`, `GSH0036`, `GSH0052`–`GSH0059`, `GSH0088`–`GSH0090`, `GSH0106`–`GSH0114` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Compiler limits & analyzer rules | `GSH0048`, `GSH0102`–`GSH0103`, `SLQ0001`, `RS0030` | [Diagnostics Catalog](diagnostics/00_index.md) |

---

## 7.2 Runtime Exceptions

While device-side execution on the GPU fundamentally enforces a zero-allocation guarantee and prohibits dynamic exceptions, host-side execution and orchestration may throw runtime exceptions when encountering invalid configurations, CPU-side intrinsic misuse, or native driver failures.

### GpuOnlyException

- **Namespace:** `Kassyi.GSharp.Core`
- **Inherits from:** `System.InvalidOperationException`

Thrown when a GPU-only intrinsic or execution context coordinate property (e.g., `Gpu.SyncThreads()`, `ThreadIndex.X`) is evaluated on the host CPU outside a kernel launch.

These members are transpiled into CUDA C++ when they appear in a kernel. When a kernel runs on the managed CPU path, `ManagedGpuContext.IsActive` is `true` on its threads and the members return the values of the simulated thread. Called from ordinary host code, where no launch is active, they throw this exception immediately.

```csharp
try
{
    // Calling GPU intrinsics directly on CPU throws GpuOnlyException
    Gpu.SyncThreads();
}
catch (GpuOnlyException ex)
{
    Console.WriteLine($"Host execution blocked: {ex.Message}");
}
```

The class has two static helpers for the bodies of GPU-only members:

| Member | Description |
| :--- | :--- |
| `static void Throw()` | Throws a new `GpuOnlyException`. Use it as the body of a `void` member. |
| `static T Throw<T>()` | Throws a new `GpuOnlyException`; the return type lets it stand where an expression of type `T` is expected (`public static int Lane => GpuOnlyException.Throw<int>();`). It never returns. |

### CSharpExecutionUnsupportedException

- **Namespace:** `Kassyi.GSharp.Core`
- **Inherits from:** `System.InvalidOperationException`

Thrown when a kernel launched under [`KernelExecution.CSharp`](execution_context/GpuExecution.md) cannot run one GPU thread at a time. This happens when it reaches a barrier, a warp operation, shared memory, or code whose meaning only the generated code gives (an operator macro, a floating-point StackLinq `Sum`).

When the compiler finds such an operation in the kernel or the device functions it calls, the launcher throws before any thread runs. An operation reached through a delegate throws when a thread reaches it. To run such a kernel, launch it under `KernelExecution.Default` or `KernelExecution.Managed` instead.

```csharp
try
{
    using (GpuExecution.Use(KernelExecution.CSharp))
    {
        Kernels.LaunchReduceKernel(data, blockDimX: 256); // the kernel calls Gpu.SyncThreads()
    }
}
catch (CSharpExecutionUnsupportedException ex)
{
    Console.WriteLine(ex.Message); // names the kernel and the operation
}
```

### CudaException

- **Namespace:** `Kassyi.GSharp.Runtime.Interop`
- **Inherits from:** `System.Exception`

Thrown when a native CUDA Driver API invocation fails (returns a `CUresult` other than `CUDA_SUCCESS` / `0`).

Common failure scenarios include (the `CudaException.Result` value of type `CUresult`):

- `CudaErrorOutOfMemory` (2): Insufficient device VRAM during buffer allocation (`cuMemAlloc_v2`).
- `CudaErrorInvalidValue` (1): Invalid grid or block launch dimensions, null pointers, or mismatched kernel parameter signatures.
- `CudaErrorNoDevice` (100): No CUDA-capable GPU detected on the host system.
- `CudaErrorIllegalAddress` (700): The kernel accessed an invalid device address (e.g., an out-of-bounds pointer dereference).
- `CudaErrorLaunchFailed` (719): An unspecified device exception occurred during kernel execution.

`CudaException` is only surfaced for a real GPU fault, hardware trap, or CUDA Driver API failure. On `sm_70` and later, a check that fails inside G# device code does not trigger a hardware trap: the failing thread records the error and exits so the kernel completes and the context stays usable.

Normally the launcher then throws the matching .NET exception, with no `InnerException`. An unchecked `Launch{Kernel}Ptr` does not synchronize, so the exception surfaces later. Any G# synchronization (such as `CudaStream.Synchronize`) throws it, also one of another stream: the error record is not tied to a stream, so a successful synchronization of the launching stream does not prove that the launch succeeded. A later launch can throw it too: the launches take their error records from a ring of 256, and a launcher that reuses the record of an unread error throws that error before it launches. A direct `CudaDriverApi.cuStreamSynchronize` does not read the record. The exception is a `Ptr` launch of a kernel with a `ref` or `out` array parameter: reading the array back synchronizes the stream, and the launcher throws before it returns.

A kernel fault (illegal address, launch failure, trap, ...) can come with an error that G# device code recorded before it stopped. In that case the launcher throws the matching .NET exception, with the `CudaException` as its `InnerException`.

The host may fail to allocate the error record. Then a failing check executes a hardware trap, even on `sm_70` and later. The launch surfaces a `CudaException`, and the context becomes unusable.

The .NET exception populates `Exception.Data` (`GSharp.ErrorCode`, `GSharp.ThreadIndex`, `GSharp.BlockIndex`, `GSharp.MemberName`, and `GSharp.SourceLocation`; see [Exceptions raised by device code](#exceptions-raised-by-device-code) and [6.3 Undefined behavior is an error](../01_language/06_semantics.md#63-undefined-behavior-is-an-error)).

### Exceptions raised by device code

G# does not compile kernels at run time; they are compiled when the project is built. A check that fails in device code (an index out of range, a division by zero, a `checked` overflow, a null reference) records an error code and its source location. The launcher then throws the matching .NET exception on the host. `GSharpErrorMapper` in `Kassyi.GSharp.Runtime.Aot` maps the code to one of these:

- `IndexOutOfRangeException`
- `DivideByZeroException`
- `OverflowException`
- `NullReferenceException`
- `ArgumentException`
- `ArgumentOutOfRangeException`
- `NotSupportedException`
- `InvalidOperationException`
- `InsufficientExecutionStackException`, when a thread overflows its native stack under `GSharpNativeBarrierModel=Stack`
- `InsufficientExecutionStackException`, when a device function that can call itself finds its thread stack nearly used up on the managed or native CPU path (C# would fail with `StackOverflowException`)

See the [Exception Handling and Diagnostics Guide](../04_guides/03_exception_handling_guide.md).

---

## See also

### Language Specification

- [1. Language Specification](../01_language/00_index.md)
- [5. Limitations and Diagnostics](../01_language/05_limitations.md)

### BCL API > Diagnostics

- [Transpiler and Analyzer Diagnostics (GSHxxxx)](diagnostics/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../04_guides/00_index.md)
- [3. Exception Handling and Diagnostics Guide](../04_guides/03_exception_handling_guide.md)
