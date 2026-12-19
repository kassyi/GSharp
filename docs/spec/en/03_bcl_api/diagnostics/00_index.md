---
title: "Transpiler and Analyzer Diagnostics (CURIxxxx)"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Comprehensive catalog of compiler errors, warnings, and analyzer rules emitted by Curius."
---

# Transpiler and Analyzer Diagnostics (CURIxxxx)

The Curius compiler and Roslyn analyzers enforce GPU safety and memory management rules at compile-time. When a constraint is violated, the build system reports one of the following diagnostic codes.

## Diagnostic Codes

| ID | Severity | Title |
| :--- | :--- | :--- |
| [CURI0000](CURI0000.md) | Info | AOT Artifact Error |
| [CURI0001](CURI0001.md) | Error | Object creation not supported in GPU kernels |
| [CURI0002](CURI0002.md) | Error | String usage not supported in GPU kernels |
| [CURI0003](CURI0003.md) | Error | Unsupported syntax in GPU kernel |
| [CURI0004](CURI0004.md) | Error | GPU method return type must be void or blittable |
| [CURI0005](CURI0005.md) | Error | GpuBigIntExpr is discarded without being evaluated |
| [CURI0006](CURI0006.md) | Error | InlinePtx argument must be a string literal |
| [CURI0007](CURI0007.md) | Error | Foreach is not allowed in GPU kernels |
| [CURI0008](CURI0008.md) | Error | LINQ is not allowed in GPU kernels |
| [CURI0009](CURI0009.md) | Error | Implicit var with literal needs suffix |
| [CURI0010](CURI0010.md) | Error | Curius Prelude missing |
| [CURI0011](CURI0011.md) | Error | Macro lambda requires a parameter |
| [CURI0012](CURI0012.md) | Error | Macro arguments must be compile-time constants |
| [CURI0013](CURI0013.md) | Warning | Excessive static shared memory usage |
| [CURI0014](CURI0014.md) | Warning | Large struct passed by value (Deprecated) |
| [CURI0015](CURI0015.md) | Warning | Auto-allocated array in loop |
| [CURI0016](CURI0016.md) | Error | Unroll factor must be a non-negative compile-time constant |
| [CURI0017](CURI0017.md) | Error | Unroll hint must precede a loop |
| [CURI0018](CURI0018.md) | Error | GPU intrinsic called from host |
| [CURI0019](CURI0019.md) | Error | Manual GetEnumerator calls are not supported |
| [CURI0020](CURI0020.md) | Error | Missing IDisposable implementation |
| [CURI0021](CURI0021.md) | Warning | Undisposed GPU resource (Deprecated) |
| [CURI0022](CURI0022.md) | Error | Undisposed GPU scope |
| [CURI0023](CURI0023.md) | Error | Property getter side-effect |
| [CURI0024](CURI0024.md) | Error | Cast operator side-effect |
| [CURI0025](CURI0025.md) | Error | Unguarded multi-allocation |
| [CURI0026](CURI0026.md) | Error | Static disposable allocation |
| [CURI0027](CURI0027.md) | Error | Disposing borrowed resource |
| [CURI0028](CURI0028.md) | Error | Disposable resource in Default Interface Method |
| [CURI0029](CURI0029.md) | Warning | Manual unmanaged allocation detected |
| [CURI0030](CURI0030.md) | Error | Gpu.SyncGrid requires [GpuKernel(Cooperative = true)] |
| [CURI0031](CURI0031.md) | Error | Direct invocation of [GpuKernel] is prohibited |
| [CURI0032](CURI0032.md) | Error | Unrolled loop bounds must be statically deterministic |
| [CURI0033](CURI0033.md) | Warning | Unrolled loop may be silently ignored |
| [CURI0034](CURI0034.md) | Error | The 'params' modifier is prohibited in GPU device code |
| [CURI0035](CURI0035.md) | Error | Cannot call parallel-dependent processing from a single-thread context |
| [CURI0036](CURI0036.md) | Error | GPU code type must be partial |
| [CURI0037](CURI0037.md) | Error | Barrier in a lambda or local function that the CPU dialects do not split |
| [CURI0038](CURI0038.md) | Error | Exception handling is not supported in GPU kernels |
| [CURI0039](CURI0039.md) | Error | ref structs cannot be held across barrier synchronization |
| [CURI0040](CURI0040.md) | Error | goto statements cannot cross barrier synchronization |
| [CURI0041](CURI0041.md) | Error | Stack pointers cannot be held across barrier synchronization |
| [CURI0042](CURI0042.md) | Error | Gpu.SyncThreads() cannot be called from methods that are not GPU code |
| [CURI0043](CURI0043.md) | Error | Gpu.SyncThreads() cannot be called inside a fixed block |
| [CURI0045](CURI0045.md) | Error | Recursive local functions cannot contain Gpu.SyncThreads() |
| [CURI0046](CURI0046.md) | Error | async, await, and yield return are prohibited in GPU kernels |
| [CURI0047](CURI0047.md) | Error | The lock statement is prohibited in GPU kernels |
| [CURI0048](CURI0048.md) | Error | Source Generator Internal Error |
| [CURI0049](CURI0049.md) | Error | [TakesOwnership] applied to non-IDisposable type |
| [CURI0050](CURI0050.md) | Error | [TakesOwnership] is only allowed on constructor parameters |
| [CURI0051](CURI0051.md) | Error | Cannot take ownership of a reference parameter |
| [CURI0052](CURI0052.md) | Error | Native API definition is not valid YAML |
| [CURI0053](CURI0053.md) | Error | Native API definition violates the schema |
| [CURI0054](CURI0054.md) | Warning | An intrinsic is not implemented by the target dialect |
| [CURI0055](CURI0055.md) | Error | Identifier containing '__' is reserved |
| [CURI0056](CURI0056.md) | Error | GPU method name is a C++ keyword (Deprecated) |
| [CURI0057](CURI0057.md) | Error | Malformed trusted key line |
| [CURI0058](CURI0058.md) | Error | Structs of two assemblies share one AotContexts name |
| [CURI0059](CURI0059.md) | Error | A kernel declares or makes Curius generate a member that its class already has |
| [CURI0060](CURI0060.md) | Error | User-defined operators are not supported in GPU code |
| [CURI0061](CURI0061.md) | Error | Device functions that reach a barrier cannot be recursive |
| [CURI0062](CURI0062.md) | Error | A call that suspends at a barrier is not supported in this context |
| [CURI0063](CURI0063.md) | Warning | Shared memory declarations on one line share a buffer in managed execution |
| [CURI0064](CURI0064.md) | Error | Kernel parameters exceed the parameter space limit |
| [CURI0065](CURI0065.md) | Error | Non-const static fields and properties are not supported in GPU code |
| [CURI0066](CURI0066.md) | Error | Instance [GpuDeviceFunction] method is not supported in this form |
| [CURI0067](CURI0067.md) | Error | Disposable resource is created and discarded |
| [CURI0068](CURI0068.md) | Error | Disposable local is never disposed |
| [CURI0069](CURI0069.md) | Error | SharedMemory element type must not be disposable |
| [CURI0070](CURI0070.md) | Error | Iterator method must be a static [GpuDeviceFunction] returning IEnumerable<T> with a value-type element |
| [CURI0071](CURI0071.md) | Error | Iterator value must be consumed directly by foreach |
| [CURI0072](CURI0072.md) | Error | Unsupported construct in or around an iterator |
| [CURI0073](CURI0073.md) | Warning | Iterator expansion copies the foreach body too many times |
| [CURI0074](CURI0074.md) | Error | CopyAsyncWaitGroup count must be a compile-time constant between 0 and 7 |
| [CURI0075](CURI0075.md) | Error | Gpu.CopyAsync requires a SharedMemory<T> destination and a global memory source |
| [CURI0076](CURI0076.md) | Error | Unsupported warp matrix fragment or operation |
| [CURI0077](CURI0077.md) | Warning | Dynamic SharedMemory<T> reached by only some threads or with a thread-dependent count |
| [CURI0078](CURI0078.md) | Error | Struct cannot be laid out on the device |
| [CURI0079](CURI0079.md) | Error | Struct field type has no device representation |
| [CURI0080](CURI0080.md) | Warning | Struct array or returned struct is converted element by element |
| [CURI0081](CURI0081.md) | Warning | Struct array allocates the array field of each element |
| [CURI0083](CURI0083.md) | Warning | Barrier that only some threads may reach, depending on the launch or on run-time values |
| [CURI0084](CURI0084.md) | Warning | Barrier after an exit that only some threads take |
| [CURI0088](CURI0088.md) | Error | Device code of another assembly is not exported |
| [CURI0089](CURI0089.md) | Error | Device code of another assembly cannot be used |
| [CURI0090](CURI0090.md) | Error | Device code of two assemblies has the same C++ name |
| [CURI0091](CURI0091.md) | Error | Stack array outlives its scope |
| [CURI0095](CURI0095.md) | Error | Warp shuffle width must be 1, 2, 4, 8, 16 or 32 |
| [CURI0099](CURI0099.md) | Warning | An AsParallel() aggregate runs sequentially in each thread |
| [CURI0100](CURI0100.md) | Warning | Every block reduces the whole sequence of an AsParallel() aggregate |
| [CURI0102](CURI0102.md) | Error | Method is too deeply nested or too complex to compile |
| [CURI0103](CURI0103.md) | Error | Error site ID collision in device error channel |
| [CURI0106](CURI0106.md) | Error | Kernel parameter name conflicts with a launch parameter |
| [CURI0107](CURI0107.md) | Error | A method without [GpuDeviceFunction] is called from GPU code |
| [CURI0108](CURI0108.md) | Error | Struct field type is not accessible to the generated launcher |
| [CURI0109](CURI0109.md) | Error | A method without a device implementation is called from GPU code |
| [CURI0110](CURI0110.md) | Error | The launcher of a [CudaImport] method cannot pass a parameter to the kernel |
| [CURI0111](CURI0111.md) | Error | [GpuKernel] is only allowed on an ordinary static method of a class |
| [CURI0112](CURI0112.md) | Error | Parameter type has no device representation |
| [CURI0113](CURI0113.md) | Error | Curius cannot generate the launcher of a [CudaImport] declaration |
| [CURI0114](CURI0114.md) | Warning | Curius has no launch limits for a CuriusTargetArchitectures architecture |
| [CURI0116](CURI0116.md) | Warning | No GPU of CuriusTargetArchitectures has an oversized shared memory configuration |
| [CURI0117](CURI0117.md) | Error | SharedMemory<T> count must not be negative |
| [CURI0118](CURI0118.md) | Error | A [GpuReadOnly] array is written |
| [CURI0119](CURI0119.md) | Warning | A file-local type cannot be named by the managed copy that Curius generates |
| [CURI0120](CURI0120.md) | Error | A goto jumps into the middle of a reconvergence region |
| [CURI0121](CURI0121.md) | Error | A goto reaches the inner label of chained labels from another state |
| [CURI0122](CURI0122.md) | Error | Math.Clamp is called with a constant min greater than its constant max |
| [CURI0123](CURI0123.md) | Error | A generic device function cannot be compiled for the GPU |
| [CURI0126](CURI0126.md) | Error | A generic struct creates a larger construction of itself without end |
| [CURI0127](CURI0127.md) | Error | A captured variable outlives the scope that declares it |
| [CURI0128](CURI0128.md) | Warning | A member of a generic struct that declares SharedMemory<T> gets another closed type's buffer in managed execution |
| [CURI0129](CURI0129.md) | Warning | A kernel has more than 48 KB of static shared memory |
| [CURI0130](CURI0130.md) | Error | A constant launch argument makes the launch fail |
| [CURI0131](CURI0131.md) | Warning | A launch asks for more shared memory than a target GPU has |
| [CURI0134](CURI0134.md) | Warning | Curius cannot write the managed copy of a struct member |
| [SLQ0001](SLQ0001.md) | Error | StackLinq method chain is too deep |
| [RS0030](RS0030.md) | Error | Banned API used (Curius repository builds only) |

## See Also



### Language Specification

- [1. Language Specification](../../01_language/00_index.md)
- [5. Limitations and Diagnostics](../../01_language/05_limitations.md)

### BCL API

- [BCL API and Hardware Intrinsics Reference](../00_index.md)
- [7. Diagnostics and Exceptions](../01_diagnostics_and_exceptions.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [The CPU to GPU Paradigm Shift: Anti-Patterns & Best Practices](../../04_guides/06_antipatterns_and_best_practices.md)
