---
title: "1. Generator Architecture (`Kassyi.GSharp.Compiler`)"
site: "G# Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "This document defines the internal architecture of the Ahead-Of-Time (AOT) transpilation layer implemented via Roslyn Source Generators."
---

# 1. Generator Architecture (`Kassyi.GSharp.Compiler`)

This document defines the internal architecture of the Ahead-Of-Time (AOT) transpilation layer implemented via Roslyn Source Generators.

## 1.1 Pipeline Overview

The `Kassyi.GSharp.Compiler` project intercepts the MSBuild compilation process, analyzes the C# Abstract Syntax Tree
(AST), and generates both the intermediary C++ source strings and the C# execution stubs.

```mermaid
flowchart TD
    A[MSBuild Process] --> B(Kassyi.GSharp.Compiler)
    B --> C[Syntax Receiver]
    C -->|"Detects [GpuKernel]"| D[RoslynToCudaVisitor]
    D -->|AST Translation| E[CUDA C++ Source String]
    D -->|Struct Extraction| F[C++ Struct Definitions]
    E --> G[GpuKernelGenerator]
    F --> G
    G -->|Emits| H[C# Launcher Stub .g.cs]
```

1. **Syntax Receiver**: Scans for methods decorated with the `[GpuKernel]` attribute.
2. **AST Translation**: Delegates the syntax node of the decorated method to `RoslynToCudaVisitor`.
3. **Source Construction**: Converts the C# AST into a raw CUDA C++ string.
4. **Stub Emission**: Injects a new `.g.cs` file into the host project containing a launcher method that interfaces with the G# Runtime (`GpuKernelLoader`).

## 1.2 Translation Algorithm (`RoslynToCudaVisitor`)

The core translation logic resides in the `RoslynToCudaVisitor` class, inheriting from `CSharpSyntaxWalker`. It traverses the C# syntax nodes recursively and emits equivalent C++ tokens.

### 1.2.1 Struct Extraction and Generation

During AST traversal, if the transpiler encounters a user-defined custom `struct` (whether passed by value, by pointer, or used as an array element), it tracks it in a `_usedStructs` set. Before generating the final C++ method, the transpiler dynamically emits the C++ equivalent of all collected `struct` definitions at the top of the source string to ensure type definitions are valid in CUDA.

Structs with the same name in different C# namespaces never share a C++ name: the C++ name is derived from the full C# path (e.g., a C# struct `Math.Vector2` becomes `__gsharp_ty_Math__Vector2`; see [1.2.6](#126-identifier-naming-cppnameresolver)).

> [!NOTE]
> To prevent Multiple Definition errors (e.g., `class has already been defined`) when multiple kernels utilizing the same struct are JIT-compiled together in a shared dynamic source string, the generator automatically wraps every emitted struct definition with a preprocessor header guard named after the struct's C++ name (e.g., `#ifndef __GSHARP_STRUCT___gsharp_ty_Math__Vector2__`).

### 1.2.2 Parameter Filtering

The transpiler analyzes parameter attributes during signature generation.

- Kernel parameters are not turned into C++ `#define` macros; every parameter appears in the generated signature.
- The `[GpuConstexpr]` attribute (`GpuConstexprAttribute`) marks a kernel parameter with candidate constant values,
  but the candidates are not used yet: the parameter is passed as an ordinary run-time argument. A later release
  emits one entry point per value, in which the parameter is a C++ `constexpr`.

### 1.2.3 Transpiler Dialect Architecture (Two-Tier Design)

A defining and powerful feature of the G# Transpiler is its "Two-Tier Architecture." The core AST traversal and logical analysis (e.g., semantic resolution, hoisting, control flow) are entirely decoupled from the target language's syntax generation.

This separation of concerns is achieved through the `ITranspilerDialect` interface. The `RoslynToCudaVisitor` does not hardcode C++ strings directly; instead, it delegates syntax formatting to the active Dialect.

- **Yaml Dialect Generation**: Dialects are not manually implemented in C#. Instead, the transpiler uses a data-driven YAML generation system (`YamlDialectGenerator`). Dialects are defined via `.yml` files (specifying the Backend, Capabilities, Types, and Intrinsics) which are compiled into `ITranspilerDialect` C# classes (e.g., `GSharpCudaDialect.g.cs`) at build-time.

- **Current Implementation**: The transpiler utilizes two distinct dialects during the build process:
    1. **`StandardCppDialect` (CPU paths)**: Transpiles C# into standard C++17, compiled as a shared library for the
       native CPU path, which reproduces the GPU result to check it. OpenMP (`#pragma omp parallel for`) runs the
       blocks of the grid in parallel, and the threads of each block run in turn inside its iteration, as state
       machines that stop at each barrier when the kernel has barriers or warp operations.
       Barrier synchronization (`Gpu.SyncThreads()`) and warp shuffle operations (`Warp.ShuffleSync`) are supported
       via `StateMachineLowerer` and `WarpInstructionRewriter`.
    2. **`GSharpCudaDialect` (Hardware Execution)**: Layers G# over NVIDIA's CUDA C++. It handles the translation of
       C# syntax into valid CUDA C++ equivalents, maps mathematical built-ins to fast PTX hardware intrinsics (e.g.,
       `__expf`), and manages execution grid dimensions. The compiled CUDA Fatbin payload is signed with a trailing
       64-byte Ed25519 digital signature.

Both dialects share core responsibilities like converting C# `ref` to C++ pointers, pointer-arithmetic array accesses, and resolving custom struct dependencies.

- **Future-Proof Extensibility**: Because of this decoupling, G# can easily "speak" different languages. By simply defining a new dialect (e.g., `OpenCLDialect`, `MetalDialect`, or `HlslDialect`) and swapping the `ITranspilerDialect` implementation, the exact same C# kernel can be natively compiled for AMD, Apple Silicon, or DirectX backends without rewriting the core AST transpilation engine.

### 1.2.4 Structural Macro Expansion (`MacroTranspiler`)

To provide C# developers with idiomatic, high-level control structures without incurring runtime delegate invocation overhead, the G# compiler incorporates a dedicated `MacroTranspiler` subsystem based on extensible transpiler rules.

Instead of translating AST nodes directly into literal C++ function calls, the `MacroTranspiler` intercepts specific method invocations (such as `Gpu.GridStrideLoop` and `Gpu.ForUnroll`) and performs deep structural rewriting of the AST at compile-time (e.g., lambda inlining and native CUDA `for` loop emission).

> [!NOTE]
> For a detailed explanation of the supported macros, their C# syntax, and the resulting CUDA C++ equivalent code, please refer to the API reference:
> **[Gpu Class Reference](../03_bcl_api/gpu_class/00_index.md)**.

### 1.2.5 Call-Site Argument Normalization and Constant Default Synthesis

In C++, function call syntax strictly requires arguments to match the declaration parameter order, and omitting optional arguments depends on default values present in the C++ declaration header. To ensure full compatibility with modern C# call-site ergonomics without violating static determinism, `InvocationExpressionTranspilerRule` performs compile-time argument normalization:

1. **Semantic Symbol Resolution**: During AST traversal of an `InvocationExpressionSyntax`, the rule queries `IMethodSymbol.Parameters` from Roslyn's `SemanticModel`.
2. **Positional and Named Binding**: Each parameter declared in the method signature is sequentially bound. Named arguments (`NameColonSyntax`) are mapped by parameter name and normalized into their declaration sequence, regardless of caller order (e.g., `Method(b: 2, a: 1)` emits `Method(1, 2)`).
3. **Default Constant Synthesis**: If an optional parameter is omitted by the caller (`IParameterSymbol.HasExplicitDefaultValue`), the transpiler synthesizes the compile-time default constant literal directly into the argument list (e.g., `Method(10)` emits `Method(10, 0)`). Default expressions are extracted from the declaring syntax (`ParameterSyntax.Default`) or formatted deterministically from `ExplicitDefaultValue` into C++ literal syntax (with appropriate type suffixes and `nullptr` mapping).
4. **Variadic `params` Support**: For methods with `params` array arguments, trailing positional arguments are emitted sequentially without loss of caller ordering.
5. **Evaluation Order**: C# evaluates the arguments in the written order; C++ evaluates them in an unspecified order. When an argument changes what another reads (a `ref` argument, an increment, a call that writes memory), or a constructor's arguments are written in another order than its parameters, the call is emitted as an immediately invoked lambda that stores the arguments in `__gsharp_seq_<n>` temporaries in the written order and then calls the function (§1.6).

### 1.2.6 Identifier Naming (`CppNameResolver`)

The transpiler derives the C++ name of every user declaration from its symbol rather than copying the C# text. Any legal C# name can therefore be used, including C++ keywords (`register`, `template`), alternative tokens (`and`, `not`), verbatim identifiers (`@class`), CUDA built-ins (`threadIdx`), standard macros (`NULL`), and names the generated code calls itself (`min`).

| Declaration | Generated name |
| :--- | :--- |
| Parameter, local, `out var`, `foreach` variable, label, local function, lambda parameter | `__gsharp_id_{ordinal}_{name}`, where `ordinal` is the declaration's position within the containing method |
| Instance field or property of a struct that G# emits | `__gsharp_mb_{name}` |
| Backing field of a property of such a struct whose accessors use the `field` keyword | `__gsharp_bf_{property name}` (the accessors keep `__gsharp_mb_{name}`) |
| Struct that G# emits | `__gsharp_ty_{path}` |
| Type parameter | `__gsharp_tp_{name}` |
| Static `[GpuDeviceFunction]` method | `__gsharp_fn_{path}` |
| `[GpuKernel]` entry point | `__gsharp_k_{path}`; the CPU dialect also emits `__gsharp_launch_{path}` (exported launcher) and `__gsharp_context_{path}` (per-thread context), and the managed CPU path `__gsharp_statemachine_{path}` |
| `[GpuDeviceFunction]` on the managed CPU path | `__gsharp_statemachine_{path}` and `__gsharp_frame_{path}` for a function that suspends; `__gsharp_managed_{path}` (the managed version) for one that does not and expands an operator macro, directly or through a call |
| Members of dialect-mapped types (`float4.x`), prelude types, external names | unchanged |

The ordinal keeps distinct symbols distinct even when lowering flattens their scopes, for example when the CPU dialect hoists locals into the per-thread context struct. [GSH0055](../03_bcl_api/diagnostics/GSH0055.md) rejects `__` in user identifiers, so these names cannot collide with user code. Because every name is derived, a C++ keyword is an ordinary method or type name ([GSH0056](../03_bcl_api/diagnostics/GSH0056.md) is retired).

#### Global names

Types, device functions and kernels share one C++ scope, so their names encode the whole C# path of the declaration, and two different declarations never get the same name:

- The path is the namespaces, the containing types and the declaration itself, joined with `__` (`N1.Outer.Inner` becomes `N1__Outer__Inner`; a device function `Math.Clamp` becomes `__gsharp_fn_Math__Clamp`).
- Inside one segment, `_` is written as `_u` and any character other than an ASCII letter or digit as `_x` followed by six hexadecimal digits, so `A.B_C` (`A__B_uC`) and `A.B.C` (`A__B__C`) stay apart.
- A segment may carry markers after the name: `_a{n}` for a generic arity (`G<T>` and `G<T, U>` differ), `_f{n}` for a `file` type (its position among same-named `file` types, ordered by file path), and `_o{n}` for an overloaded method (its position in declaration order among the methods with that name in the type). Each overload therefore has its own C++ name, and the overload that C# selected is the one that runs; C++ overload resolution, which differs from C# (an `int` argument is ambiguous between `long` and `double`), never applies.
- A constructed generic struct uses the name of its definition; the type arguments become C++ template arguments.
- A name longer than 200 characters is cut and ends with `_h` and a 10-digit hash of the whole name.

The generated wrapper source of a kernel class is added under the encoded path of the class (`N1__K.g.cs`), so kernel classes with the same name in different namespaces can coexist.

When nvcc or the host C++ compiler fails, the build log adds a line that maps the generated names in its output back to C# names (`__gsharp_id_0_data = data`, `__gsharp_fn_Math__Clamp = Math.Clamp`).

C# names written inside a `Gpu.InlinePtx` string literal are not renamed; reference C# values through interpolation holes instead (see [Gpu.InlinePtx](../03_bcl_api/gpu_class/InlinePtx.md)).

## 1.3 Output Buffer Contract & Auto-Allocation

Traditionally, standard C# methods can return arbitrary values, while GPU kernels are required to return `void`. G# bridges this gap by offering two approaches to outputting data:

**1. Explicit Output Buffer Contract (`void` kernels)**
This is the recommended approach for strict Zero-Allocation environments:

1. Allocate an output array (e.g., `float[] results`) on the host.
2. Pass it directly into the generated `Launch` wrapper.
3. The transpiler seamlessly maps this array to a device pointer and copies the mutated data back to the host after execution.

**2. Auto-Allocated Returns (Value/Array returning kernels)**
For developer ergonomics, `[GpuKernel]` methods can return unmanaged value types or single-dimensional arrays. When a kernel specifies a non-void return type:

1. The `Launch` method dynamically allocates an output array of size `gridDim * blockDim` on the host.
2. Under the hood, the transpiler injects an implicit `__gsharp_auto_result` device pointer into the kernel signature.
3. Each thread evaluates the `return` statement and assigns the result directly into `__gsharp_auto_result[tid]`.
4. The populated array is returned directly by the `Launch` wrapper. When the returned struct lays out differently on the device ([GSH0080](../03_bcl_api/diagnostics/GSH0080.md)), the device writes it in its own layout into a shadow array, which the launcher converts back element by element (`Unmarshal_`) before returning.

## 1.4 Stub Emission (`GpuKernelGenerator`)

Once the CUDA C++ string is constructed, `GpuKernelGenerator` injects a launcher method into the user's codebase.

### 1.4.1 Generated Host API Specifications

The transpiler strictly adheres to the following naming conventions and rules when emitting the host launcher:

1. **Partial Class Injection**: The Source Generator enhances the user's kernel class (which must be declared with the `partial` modifier, enforced by `GSH0036`) by emitting additional launcher methods and nested interop contexts directly into `[ContainingType]` (e.g., `MyKernels`).
2. **Method Prefix**: The generated method name is always `Launch` followed by the original kernel name (e.g., `Launch[KernelName]`). For raw pointer / device-memory dispatch, a companion overload `Launch[KernelName]Ptr` is generated.
    - **Both dialects**: the CUDA and the CPU dialect emit the same launchers with the same signatures and accessibility (`Launch[KernelName]`, `Launch[KernelName]Ptr`, and the typed `Launch[KernelName]Ptr` of an overloaded kernel), so code that calls them builds with either dialect. On the CPU dialect, `Launch[KernelName]Ptr` takes host addresses and calls the native CPU launcher through an unmanaged function pointer (`delegate* unmanaged[Cdecl]`, from `CpuKernelLoader.LoadAotKernelPtr`). It runs only on the native CPU path for now: on the managed path (`KernelExecution.Managed`, or no native library) it throws `NotSupportedException`, and under `KernelExecution.CSharp` it throws as the CUDA one does.
    - **Overloaded kernels**: `Launch[KernelName]` stays a C# overload with the kernel's own parameter types. Because the `IntPtr` form of `Launch[KernelName]Ptr` would erase the element types, an overloaded kernel's public `Launch[KernelName]Ptr` takes each array-like and `ref` / `out` parameter as a typed `GpuBuffer<T>` and forwards to a private `IntPtr` implementation. The other per-kernel host members are keyed `[KernelName]__o{n}`. Kernels whose launch wrappers or warmup methods still get the same name and parameter types (overloads such as `int[]` and `ref int`, or `Scale(ref S)` and `ScalePtr(nint)`, whose `LaunchScalePtr` both take an `IntPtr`) are reported as [GSH0059](../03_bcl_api/diagnostics/GSH0059.md).
3. **Trailing Execution Dimensions and Configuration**: The generator appends eight implicit trailing parameters to every launcher method to control CUDA execution dimensions, dynamic shared memory, and compile-time macro definitions (`gridDimX/Y/Z` and `blockDimX/Y/Z` defaulting to 1, `sharedMemBytes` defaulting to 0, `hStream` defaulting to `default`, and `macros` of type `ReadOnlySpan<KeyValuePair<string, string>>` defaulting to `default`).
4. **Return Value Array Mapping**: If the kernel returns `void`, the launcher returns `void`. If the kernel returns a value type `T`, the launcher returns an array `T[]` allocated to the size of `gridDim * blockDim`.
5. **Parameter Default Values Preservation**: If a kernel entry point (`[GpuKernel]`) defines default parameter values (e.g., `int stride = 1`), `WrapperEmitter` preserves those default values in the generated host launcher method signature. Callers on the CPU host can invoke the kernel without providing trailing optional arguments or using C# named arguments directly.

```csharp
// Original Kernel Signature
// public partial class MyKernels {
//     [GpuKernel] public static T KernelName(int arg1, int stride = 1) { ... }
// }

// Generated Launcher Signature (in partial class MyKernels)
public partial class MyKernels
{
    public static T[] LaunchKernelName(
        int arg1, // Original parameters
        int stride = 1, // Preserved default parameter value
        uint gridDimX = 1, uint gridDimY = 1, uint gridDimZ = 1,
        uint blockDimX = 1, uint blockDimY = 1, uint blockDimZ = 1,
        uint sharedMemBytes = 0,
        IntPtr hStream = default,
        ReadOnlySpan<KeyValuePair<string, string>> macros = default);
}
```

6. **Launch Limits**: Before any work, every launcher (CUDA, native CPU and managed, and the `[CudaImport]` / YAML `moduleName` launchers of external modules) checks the launch dimensions against the limits that every GPU enforces, through `LaunchLimits.CheckLaunch`: each dimension at least 1, `gridDimX` at most 2^31 - 1, `gridDimY` and `gridDimZ` at most 65535, `blockDimX` and `blockDimY` at most 1024, `blockDimZ` at most 64, and at most 1024 threads per block. A launch beyond them throws `ArgumentOutOfRangeException` whose `ParamName` is the dimension, on every path; the CUDA path no longer leaves it to the driver's `CUDA_ERROR_INVALID_VALUE`. In addition, the CPU launchers (native, managed and the C# execution, and the C# execution of a CUDA build) check `sharedMemBytes` plus the static shared memory of the kernel (taken as 0 for now) against the smallest shared memory per block with opt-in over the GPUs the fatbin may run on (§1.5.1), through `LaunchLimits.CheckTargetSharedMemory` (the native and managed launchers make it in the same call as the dimension check, `LaunchLimits.CheckCpuLaunch`), and throw `ArgumentOutOfRangeException` (`ParamName` `sharedMemBytes`) before any thread runs (for example, `G#: sharedMemBytes 101377 plus 0 bytes of static shared memory exceeds the 101376 bytes of shared memory per block of the target GPU sm_86 (GSharpTargetArchitectures); the GPU rejects the launch with CUDA_ERROR_INVALID_VALUE (Kernels.ReduceKernel).`); the CUDA path checks the real device instead (`DynamicSharedMemoryOptIn`). For a kernel with `AllowOversizedSharedMemory`, the generator takes the limit of each target GPU from its oversized shared memory configuration when it has one (compute capability 10.7: 334848 bytes), so the constant of the CPU check is raised only when every target GPU has one. A kernel without the property gets the same constant as before; when the two limits differ, its check also receives the oversized limit, to name the property in the message. The CUDA launcher of a kernel with the property calls `DynamicSharedMemoryOptIn.Prepare` with `allowsOversizedSharedMemory: true`: a request above the opt-in limit of the device sets `CU_FUNC_ATTRIBUTE_SHARED_MEMORY_MODE` to `ALLOW_OVERSIZED_SHARED_MEMORY` once per function, when the device reports an oversized limit (`CuDeviceAttribute.MaxOversizedSharedMemoryPerBlock`) that holds the request. The CPU paths accept every launch that the GPU accepts and reject what any of the declared target GPUs rejects, and the run time or the memory of the machine never adds a limit. The launcher counts the blocks of the grid in 64 bits and the native CPU launcher runs them with a 64-bit loop. The managed path still keeps a context for every thread of the grid in one array, so a launch with more threads than `Array.MaxLength` throws `NotSupportedException` there (an implementation limit of that path, tracked in #1443).

### 1.4.2 Ahead-Of-Time (AOT) Fatbin Loading

The generated launcher method does **not** dynamically construct or compile C++ strings at runtime. Instead, it utilizes an Ahead-Of-Time (AOT) loading strategy:

1. The launcher invokes `GpuKernelLoader.LoadAotKernel` to load a pre-compiled `.fatbin` or `.dll` payload directly from disk.
2. The `macros` argument in the launcher signature (intended for dynamic `#define` injections) is unused in the current AOT implementation.

### 1.4.3 Zero-Allocation Pointer Marshaling

The launcher generates `unsafe` memory marshaling code to construct the kernel parameters array. To achieve zero-allocation kernel dispatch, the launcher allocates the parameter array on the stack using `stackalloc void*[N]`, completely bypassing the garbage collector (GC) and eliminating heap allocation overhead.

- **Array Marshaling**: If a parameter is an array, the launcher automatically computes its byte size, allocates GPU memory (`cuMemAlloc_v2`), pins the host array (`GCHandle.Alloc`), and copies the data Host-to-Device (`cuMemcpyHtoD_v2`).

### 1.4.4 Deep Struct Marshaling

To support advanced contexts (e.g., `NttContext` in GpuBigInt) containing managed arrays (`T[]`), the transpiler implements a recursive Deep Struct Marshaling protocol.

When a struct parameter is detected, the `GpuKernelGenerator` recursively traverses its AST graph to locate any internal `IArrayTypeSymbol` fields. If found, the generator emits:

1. **Shadow Structures**: A native proxy struct (e.g., `__Native_NttContext`) where all `T[]` fields are replaced with `IntPtr`.
2. **Deep Allocation**: During invocation, `Marshal_NttContext` performs a deep traversal. For every non-null host array field (including arrays of custom structs), it computes the total byte length, issues `cuMemAlloc_v2`, pins the host array with `GCHandle`, executes a `cuMemcpyHtoD_v2`, and injects the resulting GPU device pointer into the corresponding `IntPtr` field of the shadow structure. If it is an array of custom structs, it dynamically allocates a temporary shadow array (`__Native_T[]`) on the host, recursively marshals each element, and then pins and copies the shadow array to the device.
3. **Data Recovery**: After kernel execution, `Unmarshal_NttContext` traverses the shadow struct and issues `cuMemcpyDtoH_v2` calls to pull modified array data from the GPU back into the host's managed arrays before cleaning up the handles.

> [!IMPORTANT]
> This implicit deep marshaling empowers developers to pass complex, nested C# objects into the GPU without manually writing verbose and unsafe P/Invoke memory management code.
> However, deep marshaling applies **only to the standard `Launch*` (host-array) path**. The zero-allocation
> `Launch*Ptr` overload (which expects pre-allocated device pointers) takes the native shadow struct
> (`AotContexts.<Name>`), whose array fields are device pointers, so a struct that contains managed arrays (`T[]`)
> does not convert to its parameter type and the call does not compile.

```csharp
// Execution Context: G# Kernel (GPU)
// Example: A struct containing a managed array field
public struct AdvancedContext
{
    public float[] Data;
}

public partial class MyKernels
{
    [GpuKernel]
    public static void Process(AdvancedContext ctx) { /* ... */ }
}

// Host Invocation:
var ctx = new AdvancedContext { Data = new float[100] };

// ✅ Allowed: The host-array launcher automatically performs deep struct marshaling
MyKernels.LaunchProcess(ref ctx);

// ❌ Does not compile: the Ptr overload takes the native struct (AotContexts.AdvancedContext)
// whose array fields are pre-allocated device pointers, not a struct containing a managed array (T[]).
MyKernels.LaunchProcessPtr(ctx);
```

- **Scalar Marshaling**: Primitive types are passed directly using zero-allocation pointer pinning via the `fixed` statement (e.g., `fixed (float* p = &val)`). This completely eliminates the need for expensive heap allocations (such as `Marshal.AllocHGlobal`).
- **Execution & Cleanup**: The launcher invokes the runtime via `CpuKernelLoader.LoadAotKernel` (or `GpuKernelLoader.LoadAotKernel` for GPU execution) and subsequently dispatches the execution logic (e.g., `cuLaunchKernel`). Post-execution, it automatically copies the array data back Device-to-Host (`cuMemcpyDtoH_v2`) and frees all allocated device memory.
- **Compile-time Constants**: Parameters marked with `[GpuConstexpr]` (`GpuConstexprAttribute`) are marshaled as
  ordinary arguments: the candidate values are not used yet, and the specialized entry points are not emitted.

### 1.4.5 CPU Launcher Generation (`WriteCpuLauncher`)

When the transpiler is configured to use the `StandardCppDialect` (Standard C++), the generator automatically invokes
`WriteCpuLauncher`. This process emits a standard `extern "C"` C++ wrapper function named
`__gsharp_launch_<Namespace>__<Type>__<Kernel>` (e.g., `__gsharp_launch_DebugReduc__ComprehensiveSpecKernel__ProcessPhysics`
for the kernel of [the comprehensive example](03_comprehensive_example.md)). The wrapper
runs the blocks of the grid in an OpenMP `parallel for` and, inside each block, runs its threads in turn (in rounds of
a state machine when the kernel has barriers or warp operations). This enables the generated native binary to be
directly invoked from C# via P/Invoke on CPU-only machines without modifying the host C# API signature.

> [!NOTE]
> The CPU compilation task (`CompileCppToNativeTask`) supports Windows via MSVC (`cl.exe`, `vswhere.exe`) and Linux /
> POSIX via `GccClangToolchain` (`g++`, `clang++`), generating `.dll` or `.so` native shared libraries. Furthermore,
> the build process (`ArtifactHelper.cs`) appends a 64-byte Ed25519 digital signature to the end of every compiled
> artifact (`.fatbin`, `.dll`, and `.so`) for integrity validation (`AotSignatureValidator`).

## 1.5 MSBuild Configuration Properties

The `GpuKernelGenerator` reads several MSBuild properties via `AnalyzerConfigOptions` to control the compilation pipeline. These properties must be prefixed with `build_property.` when accessed:

- `GSharpTargetDialect`: Specifies the target transpilation dialect (e.g., `Cuda` or `Cpu`).
- `GSharpEmitSource`: If `true`, the compiler embeds the generated C++ source in the assembly as string constants (`{Kernel}_Source` and the shared `Source` of the prelude and device code classes). A user who needs the whole translation unit concatenates the shared prelude, the shared device code and `{Kernel}_Source`. Defaults to `false` when unset.
- `IntermediateOutputPath`: Used to determine where to output generated artifacts and intermediate files.
- `GSharpExportDeviceCode`: If `false`, the assembly writes no device code records for other assemblies and no managed state machines for them (§1.7). Defaults to `true` when unset. Set it to `false` in an application or a test assembly that no other assembly calls into; a library keeps the default.
- `GSharpNativeBarrierModel`: Selects how the native CPU path executes kernels that reach block barriers or warp collectives: `StateMachine` (default) or `Stack` (§1.5.5).
- `GSharpNativeStackBytes`: Per-GPU-thread reserved stack size in bytes when `GSharpNativeBarrierModel=Stack` (§1.5.5; integer multiple of `65536` from `131072` to `1073741824`, default `1048576`).

### 1.5.1 Target GPU Architectures (`GSharpTargetArchitectures`)

`GSharpTargetArchitectures` selects the GPU code that nvcc puts into the fatbin, and sets the per-block shared memory limit that the generator writes into the CPU launchers (`LaunchLimits.CheckTargetSharedMemory`). It is read by both the `GSharpCompileCuda` target and the source generator (`build_property.GSharpTargetArchitectures`) and is a list of entries separated by `;`. Each entry takes one of the forms below; `code=sm_XY` adds native code (SASS) for compute capability X.Y, and `code=compute_XY` adds PTX that the driver compiles (JIT) for the GPU at load time. `XY` is the compute capability without the dot (`89`, `100`), optionally followed by `a` or `f` (`sm_90a`, which keeps the suffix on the PTX as well).

| Entry | nvcc options |
| :--- | :--- |
| `compute_XY,sm_XY` / `compute_XY,compute_XY` | `-gencode arch=compute_XY,code=sm_XY` / `code=compute_XY` |
| `sm_XY` | `-gencode arch=compute_XY,code=sm_XY -gencode arch=compute_XY,code=compute_XY` (what `nvcc -arch=sm_XY` means) |
| `compute_XY` | `-gencode arch=compute_XY,code=compute_XY` |

Any other entry (a typo, an `arch,code` pair whose `arch` is an `sm_` architecture, a missing half) stops the build with error `GS0004`, which names the entry. The `GSharpValidateCudaArchitectures` target checks the entries in every build that sets the property, also when the CUDA compilation is skipped (no nvcc, `GSharpSkipCudaCompilation`, a project without kernels); it does not run nvcc.

When the property is empty, the default is `compute_86,sm_86;compute_86,compute_86` (`CompileCudaToFatbinTask.DefaultTargetArchitectures`):

| GPU compute capability | What runs |
| :--- | :--- |
| 8.6, 8.9 (for example RTX 30xx, RTX 40xx) | The sm_86 SASS. A cubin runs on its own major version from its minor version up |
| 8.7 (Jetson Orin, Tegra), 9.0 and newer (Hopper, Blackwell) | The compute_86 PTX, JIT-compiled by the driver on the first load and then kept in the driver's JIT cache (`CUDA_CACHE_PATH`). Tegra GPUs are not binary compatible with the desktop sm_86 SASS |
| 7.5 (Turing, T4), 8.0 (A100) | Nothing: loading the module throws `InvalidOperationException`, which names the GPU and lists the images in the fatbin |

Both default entries come from one compute_86 PTX, so the PTX costs only its space in the fatbin, not build time. To run on 7.5 or 8.0 GPUs, list them with the default entries:

```xml
<PropertyGroup>
  <GSharpTargetArchitectures>compute_75,sm_75;compute_80,sm_80;compute_86,sm_86;compute_86,compute_86</GSharpTargetArchitectures>
</PropertyGroup>
```

Each additional SASS architecture runs ptxas once more and adds its code to the fatbin. Keep the compute_86 PTX entry so that newer GPUs can still JIT-compile the module. A kernel that uses an instruction an older architecture lacks fails to build for that architecture.

Next to each fatbin, the build writes `<fatbin>.nvcc`, a record of the nvcc options, the source list, the public key the fatbin is signed with (`GSHARP_SIGNING_KEY`) and the nvcc version used. A fatbin is rebuilt when its sources are newer or when the record differs from the current command, so changing `GSharpTargetArchitectures` (or the default, the signing key or the CUDA Toolkit) rebuilds the fatbin on the next build without cleaning `obj/`. For the fatbins that `GSharpCompileCuda` builds, the record is listed in `FileWrites`, so `dotnet clean` removes it.

The record does not cover the `NVCC_PREPEND_FLAGS` / `NVCC_APPEND_FLAGS` environment variables, the version of the host C++ compiler, or the headers that the generated source includes. After changing one of them, rebuild (`dotnet build --no-incremental`) or delete the fatbins under `obj/`.

#### Shared Memory Limit of the Target GPUs

From `GSharpTargetArchitectures`, the generator finds every compute capability in its table (`GpuArchitectureLimits.Table`) that the fatbin may run on (SASS runs on its own major version from its minor version up, except Tegra `8.7`; an `a` suffix (`sm_90a`) runs on that compute capability only; an `f` suffix (`sm_100f`) runs on its family; PTX `compute_XY` runs on `X.Y` and every newer GPU) and takes the smallest per-block shared memory limit with opt-in over them (with the default setting, `sm_86`'s 99 KB = 101376 bytes):

| Compute capability | Shared memory per block (with opt-in) |
| :--- | :--- |
| 7.5 | 64 KB (65536 bytes) |
| 8.0, 8.7 (Tegra) | 163 KB (166912 bytes) |
| 8.6, 8.9 | 99 KB (101376 bytes) |
| 9.0, 10.0, 10.3, 10.7, 11.0 | 227 KB (232448 bytes; on 10.7, the 327 KB oversized mode requires a kernel marker) |
| 12.0, 12.1 | 99 KB (101376 bytes) |

When `GSharpTargetArchitectures` names a compute capability that is not in the table, the generator reports warning [GSH0114](../03_bcl_api/diagnostics/GSH0114.md) once per project with kernels. If no known compute capability is reached, only the fixed dimension limits (`LaunchLimits.CheckLaunch`) are emitted.

### 1.5.2 Native Sources and the Artifact Manifest

Each time the generator writes the native module (`Kassyi.GSharp.Kernels_{assembly}.g.cu` or `.g.cpp`, with the assembly name escaped as the generated names are (`Henicos.Benchmarks` gives `Kassyi.GSharp.Kernels_Henicos_x00002eBenchmarks`), with its `.gsym.json`), it also writes `$(IntermediateOutputPath)Kassyi.GSharp.Kernels.artifacts`, which lists the file name of that module. An assembly without kernels gets an empty list. The `GSharpCompileCuda` and `GSharpCompileCpu` targets compile only the listed `.cu` and `.cpp` files, not every such file under `obj/`, and add them, the manifest and the symbol files to `FileWrites`.

A source that an earlier build wrote and the current one did not (the other dialect after `GSharpTargetDialect` changed, an old assembly name, kernels that were all removed) is therefore not compiled again, and MSBuild's `IncrementalClean` deletes it together with its fatbin or native library at the end of the build. The generator writes nothing in an IDE design-time build, so the manifest of the last real build stays in place.

### 1.5.3 Minimum .NET SDK Version Check (GS0005)

G# builds its Roslyn source generator against Roslyn 5.9, which is bundled in .NET SDK 10.0.400 and later. Building a project that references G# with an older .NET SDK (such as SDK 10.0.303 / Roslyn 5.6) stops the build before C# compilation begins with error `GS0005`:

```
error GS0005: G# needs the .NET SDK 10.0.400 or later (Roslyn 5.9) because its source generator is built against Roslyn 5.9; this build uses <version>.
```

The `GSharpCheckMinimumSdkVersion` target in `Kassyi.GSharp.Compiler.targets` checks `$(NETCoreSdkVersion)` before `CoreCompile` using `[MSBuild]::VersionLessThan`.

### 1.5.4 Minimum CUDA Toolkit Version Check (GS0006)

The CUDA build needs the CUDA Toolkit 13.0 or later. `CompileCudaToFatbinTask` runs `nvcc --version` before it compiles, reads the release from the line `Cuda compilation tools, release <major>.<minor>, ...`, and stops the build with error `GS0006` when the major release is below 13. For nvcc 12.0 found as `nvcc` on `PATH`, the message is `G# needs the CUDA Toolkit 13.0 or later; the nvcc run as 'nvcc' is CUDA 12.0. Put a newer nvcc first on PATH, or set GSHARP_TEST_NO_CUDA=1 to build without CUDA.`

An older nvcc is not only unsupported: in the reported runs with CUDA 12.0, the build of `Kassyi.GSharp.Stdlib.GpuMath` did not finish, and cicc ran for more than 20 minutes without output. Without the check the build therefore hangs instead of failing. An output without a readable release line passes the check. The Ubuntu package `nvidia-cuda-toolkit` installs CUDA 12.0 (Ubuntu 24.04) at `/usr/bin/nvcc`; see the prerequisites for the NVIDIA repository.

### 1.5.5 Native CPU Barrier Model and Stack Sizing (`GSharpNativeBarrierModel`, `GSharpNativeStackBytes`)

- **`GSharpNativeBarrierModel`**: Accepts `StateMachine` (default) or `Stack` (validated before `CoreCompile` by `GSharpValidateNativeBarrierModel`). Under `Stack` on the CPU dialect, each GPU thread in a block runs its body on its own native stack (Windows Fibers on Windows; `mmap` with `MAP_NORESERVE` and a 64 KiB `PROT_NONE` guard page on x86-64 Linux, compiled with `-fstack-clash-protection` on GCC/Clang). Ignored on the CUDA dialect.
- **`GSharpNativeStackBytes`**: Sets the virtual address space reserved per GPU thread stack (in bytes) when `GSharpNativeBarrierModel=Stack` on the CPU dialect. Defaults to `1048576` (1 MiB, `#define __GSHARP_STACK_RESERVE_BYTES (1024u * 1024u)`). Must be an integer multiple of `65536` from `131072` (128 KiB) to `1073741824` (1 GiB) on all OSes (validated before `CoreCompile` by `GSharpValidateNativeStackBytes` in `Kassyi.GSharp.Compiler.targets`; Linux places a 64 KiB `PROT_NONE` guard region at the low end of every stack, so `131072` is the minimum on every OS).
- **Stack overflow reporting**: A GPU thread that hits its stack guard on the native CPU stack model records `GSharpErrorCode.InsufficientExecutionStack` and ends without terminating the process; the remaining threads of the block continue, and the host launcher throws `InsufficientExecutionStackException` naming the thread, block, kernel, reserved stack size in KiB, and `GSharpNativeStackBytes`.

## 1.6 Expression Lowering (IIFE)

To support expressive C# syntax like `switch` expressions, tuple swaps `(a,b) = (b,a)`, and null-coalescing `??` without incurring managed heap allocations or breaking C++ structural constraints, the transpiler employs **Immediately Invoked Function Expressions (IIFE)**.

When the transpiler encounters these nodes in the Roslyn AST, it lowers them into inline C++ lambda closures:

```cpp
// Execution Context: Generated C++ (GPU)
// C# switch expression lowered to C++ IIFE
output = [&]() {
    switch(val) {
        case 1: return 3.14f;
        default: return -1.0f;
    }
}();
```

### 1.6.1 Evaluation Order Sequences

The same lambda keeps the C# order of evaluation where C++ does not (call arguments, binary operands, the target and
the value of an assignment). `EvaluationOrder` decides from what each operand reads and writes (`ExpressionEffects`; a
call by what its callee writes, `DeviceFunctionEffects`) whether two operands interfere, and only then stores them in
temporaries, up to the last one that interferes:

```cpp
// Execution Context: Generated C++ (GPU)
// C#: a[i] = Next(ref i);   C++17 would evaluate Next(&i) before a[i]
([&]() {
auto __gsharp_seq_0 = a;
auto __gsharp_seq_1 = i;
int __gsharp_seq_2 = Next(&i);
return __gsharp_array_at(__gsharp_seq_0, __gsharp_seq_1, <site>) = __gsharp_seq_2;
}());
```

The element of a simple assignment is stored through the array and the index in temporaries: C# checks the element
(null, bounds) when it stores the value, after the right side (C# spec §12.21.2, and the CLR for an element of every
type, a struct included), so it is not bound before the right side is evaluated.

A check that may throw (`ExpressionTraps`: the null check of an array read, an integer division, a checked operation,
the value of a `Nullable<T>`, a call) interferes with a write to memory in another operand
(`ExpressionEffects.ThrowInterferesWith`): C# decides whether the write is made before the exception. A check never
interferes with a read, or with a write to a local, which ends with the thread that throws (a kernel has no `try`):

```cpp
// Execution Context: Generated C++ (CPU)
// C#: o[0] = Bump(o) + a.Length;   MSVC would check a before it calls Bump
([&]() {
auto __gsharp_seq_0 = Bump(o);
auto __gsharp_seq_1 = __gsharp_array_ref(a, <site>).length;
return __gsharp_add_i32(__gsharp_seq_0,__gsharp_seq_1);
}());
```

## 1.4 Host Launcher Stub & `AotContexts` Architecture

The `GpuKernelGenerator` enhances every class containing `[GpuKernel]` or `[GpuDeviceFunction]` methods using Roslyn `partial class` source generation (enforced by rule `GSH0036`).

Instead of emitting a separate `*Wrapper` class, the generator directly injects launch helper methods and interop metadata into the user's kernel class:

```csharp
namespace UserNamespace
{
    public partial class MyKernels
    {
        // 1. Nested AOT Context for Interop and Custom Struct Layouts
        public static partial class AotContexts
        {
            // Emitted shadow struct with explicit field offsets matching CUDA alignment
            [StructLayout(LayoutKind.Explicit, Size = 16)]
            public unsafe partial struct CustomPoint
            {
                [FieldOffset(0)] public float X;
                [FieldOffset(4)] public float Y;
            }

            public static unsafe void Marshal_CustomPoint(...) { ... }
        }

        // 2. High-Level Launch Stub (Managed Types)
        public static unsafe void LaunchMyKernel(ref CustomPoint point, ...) { ... }

        // 3. Low-Level Launch Stub (Native/Device Pointers)
        public static unsafe void LaunchMyKernelPtr(IntPtr pointPtr, ...) { ... }
    }
}
```

### 1.4.1 Role of `AotContexts`

- **Internal Encapsulation**: For 95% of application developers, `AotContexts` is an internal implementation detail managed entirely by `LaunchMyKernel(...)`.
- **Advanced Low-Level Interoperability**: For advanced scenarios (e.g., custom C++ Native P/Invoke, direct `cuLaunchKernel` invocations, or explicit zero-copy VRAM buffer allocation), developers can explicitly reference `MyKernels.AotContexts.CustomPoint` to interact directly with memory-aligned native struct representations.
- **Readable Names**: Unlike the C++ names, `AotContexts` names stay readable: the C# name of the struct without a trailing `Context`, without its namespace and without type arguments. Two different structs used by one kernel class that map to the same name (`N1.Pair` and `N2.Pair`, `FooContext` and `Foo`, `Box<int>` and `Box<long>`) are reported as [GSH0058](../03_bcl_api/diagnostics/GSH0058.md).

## 1.7 Device Code Across Assemblies (`[assembly: GpuDeviceExport]`)

A kernel can call a `[GpuDeviceFunction]` of a referenced assembly, use its structs (with their constructors, computed properties and `Dispose`), and the native module still compiles as one translation unit, so nvcc and the C++ compiler inline across the assembly boundary.

- **Library side**: the generator of the declaring assembly writes one `[assembly: GpuDeviceExport(...)]` per device function and per struct (`GSharpSharedDeviceExports.g.cs`). A record holds the transpiled text for CUDA and for C++, the global C++ names the text refers to (per dialect), the defined names (the constructors of a struct), and what the analyses of a consumer need: whether the function suspends at a barrier, reaches a block barrier, depends on parallel execution (GSH0035), reaches dynamic shared memory, and what a call writes (the effect for the C# order of evaluation). A struct is recorded by the assembly that declares it; the definition of a struct that no G# assembly records (a `Kassyi.GSharp.Core` vector type) stays in the text of the records that name it, under its include guard.
- **Consumer side**: the generator reads the records of its references from metadata (no file I/O), finds the records that its own text names (`__gsharp_fn_` / `__gsharp_ty_` / `__gsharp_ctor_`), follows their references, and places the imported text before its own device code: the declarations of the functions, the structs, the `Dispose` definitions, then the bodies (on the CPU dialects, the body of a suspending callee before its caller's, whose frame embeds the callee's). Only what is reached is copied.
- **Managed fallback**: the CPU wrapper calls the C# method of a library function; for a function that suspends, it calls the managed state machine that the library emits with its records (in the partial class that declares the function, as visible as the function: `public` when the function and its containing types are, otherwise `internal`; when the frame holds a private nested type of the class, the frame is `private`, the library emits `__gsharp_number_frame_` and `__gsharp_enter_` entries with the function's accessibility and records `PrivateManagedFrame`, and a consumer holds the frame as `object?` and runs the function through those entries). The library leaves the state machine out, and records so, when it could not compile: a containing type that is not `partial`, a file-local type that its body names, that its frame would hold or that contains it, or a suspending callee without one. A consumer whose managed form needs it gets GSH0089. For a function that does not suspend and expands an operator macro (directly or through a call), the library emits its managed version (`__gsharp_managed_{path}`, with the function's own accessibility) and records so (`ManagedVersion`); a consumer's managed code calls that version.
- **Versions**: each record carries a hash of the preludes, `InternalNames.yml` and the record format. A record written by another G# version, or one that the library's build could not transpile for the consumer's dialect, is not imported.
- **Diagnostics**: a use that the native module cannot import is reported at the use, also when the problem is in a record that the used one reaches: no record ([GSH0088](../03_bcl_api/diagnostics/GSH0088.md)), a record of another G# version or one that failed in the dialect ([GSH0089](../03_bcl_api/diagnostics/GSH0089.md)), or a C++ name that two assemblies give to the same C# path ([GSH0090](../03_bcl_api/diagnostics/GSH0090.md)). An iterator of another assembly is GSH0003.

## 1.8 Build Properties (`GSharpCheckedBuild`)

The MSBuild property `<GSharpCheckedBuild>true</GSharpCheckedBuild>` configures the transpiler and launcher stubs for synchronized device assertion and exception checking:

- **Immediate Launch Synchronization**: In checked builds, the CUDA launcher stub calls `LaunchErrorRecords.SynchronizeAndThrowIfLaunchError(hStream, epoch)` immediately following kernel launches, which synchronizes the stream and raises any device trap or invariant failure at the call site as a standard .NET exception before control returns. While the stream is being captured into a CUDA graph, the launch has not run and the call neither synchronizes (a capturing stream refuses it) nor reads a record: the error of a replay, with its source location, is thrown by the synchronization after the graph launch, as in the release build. An owned launch epoch was taken while the stream was not capturing, so only a launch without one (a captured launch, or one that found every record in use) queries `cuStreamIsCapturing`.
- **Header Preprocessor Macro**: The compiler automatically defines `#define GSHARP_CHECKED 1` at the beginning of the emitted native module prelude, enabling device-side bounds checks and assertions.
- **On-demand prelude headers**: A type of the base class library that only some modules use (a `string`, held as a view of UTF-16 code units) is defined in its own header, which is appended to the prelude of a module only when the module's device code names that type. A module that does not use it compiles not one byte more.
- **Scope Division with Issue #716**: The device error channel (#729) provides the core runtime exception channel, slot recording, block coordinate decoding, error site registration, and standard .NET exception mapping plumbing. Issue #716 builds upon this foundation by adding comprehensive device-side invariant assertions and structured bounds diagnostics across standard library math and collection primitives.

## See also

### Language Specification

- [1. Language Specification](../01_language/00_index.md)
- [1. Foundation and Domain](../01_language/01_introduction.md)

### Architecture

- [2. Compiler and Runtime Architecture](00_index.md)
- [8. Comprehensive Example](03_comprehensive_example.md)
