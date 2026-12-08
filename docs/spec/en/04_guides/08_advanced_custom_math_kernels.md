# Advanced: Extending GpuBigInt with Custom Algorithms

If you are a library contributor or a developer looking to extend GSharp by implementing entirely new arbitrary-precision mathematical algorithms (e.g., GCD, ModPow, Taylor Series expansions, or custom cryptography), this guide outlines the mandatory architectural patterns you must follow.

As explained in the earlier guides, `GpuBigInt` and `GpuBigFloat` are strictly Host-Side orchestration types. Extending the mathematical ecosystem requires a careful split between Host-side orchestration and GPU-side execution.

---

## 1. The Anatomy of a Math Algorithm

Every advanced algorithm in `Stdlib.Math` must follow this three-step orchestration pattern on the Host CPU:

1. **Sign Evaluation**: Determine the sign of the output based on the input arguments' `.IsNegative` flags.
2. **Buffer Checkout**: Checkout temporary unsigned memory buffers (`GpuBigUInt`) from the `GpuWorkspace` memory pool.
3. **Execution Dispatch**: Dispatch the unsigned math to the GPU, either by reusing existing AST operators or launching a custom `[GpuKernel]`.

Here is the architectural template for a new algorithm, let's call it `MyCustomMath`:

```csharp
// Execution Context: Host (CPU)

using System;
using Kassyi.GSharp.Stdlib.GpuMath;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

public static class MyCustomMath
{
    // The public API always runs on the Host CPU and accepts the signed wrapper
    public static GpuBigInt Compute(GpuWorkspace workspace, GpuBigInt a, GpuBigInt b)
    {
        // 1. Sign Evaluation (Host-Side)
        bool isResultNegative = a.IsNegative ^ b.IsNegative; // Example: XOR logic for multiplication-like operations

        // 2. Dispatch Unsigned Logic
        using var finalResult = new GpuBigUInt(workspace, workspace.MaxWords);
        DispatchUnsignedLogic(workspace, a.Value, b.Value, finalResult);
        GpuBigUInt absoluteResult = finalResult;

        // 3. Return a new Signed Wrapper
        return new GpuBigInt(absoluteResult, isResultNegative);
    }

    // Implementation depends on chosen strategy (see below)
    private static void DispatchUnsignedLogic(GpuWorkspace workspace, GpuBigUInt uA, GpuBigUInt uB, GpuBigUInt finalResult)
        => throw new NotImplementedException();
}
```

---

## 1.5. The Role of GpuBigUInt

You might wonder why we extract `.Value` (which returns a `GpuBigUInt`) in Step 2, instead of just passing `GpuBigInt` or operating on `GpuBigUInt` inside the kernel.

[GpuBigUInt](../03_bcl_api/math_bignum/gpu_big_int_and_uint/GpuBigUInt.md) is **also a Host-Side orchestration type**. While `GpuBigInt` handles the _sign_ (Signed Wrapper), `GpuBigUInt` handles the _memory_ (Unsigned Wrapper). It is responsible for allocating GPU memory, managing its lifecycle (`IDisposable`), and tracking references.

Because it is a managed class running on the CPU, you cannot instantiate or call methods on `GpuBigUInt` inside a GPU kernel.

When you pass a `GpuBigUInt` as an argument to a `[GpuKernel]` from the Host, the GSharp transpiler automatically unwraps it. The kernel itself only ever sees the underlying `DevicePointer`—represented in C# as a raw `uint[]` buffer. Therefore, your custom kernel signature must accept `uint[]`, not `GpuBigUInt`.

---

## 2. Choosing an Execution Strategy

When implementing the actual `DispatchUnsignedLogic`, you have two choices depending on the complexity of your algorithm.

### Strategy A: Reusing the AST (Expression Trees)

If your new algorithm can be expressed purely as a combination of existing basic operations (Addition, Subtraction, Multiplication, Division), **do not write a custom kernel**. Instead, construct an Expression Tree (AST) using the existing operators and call `.Evaluate()`.

```csharp
// Execution Context: Host (CPU)

using Kassyi.GSharp.Stdlib.GpuMath;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

public static class MyCustomMath_StrategyA
{
    // ... Compute() method from above ...

    private static void DispatchUnsignedLogic(GpuWorkspace workspace, GpuBigUInt uA, GpuBigUInt uB, GpuBigUInt finalResult)
    {
        // Re-wrap temporarily just to build the AST
        var tempA = new GpuBigInt(uA);
        var tempB = new GpuBigInt(uB);

        // Build the AST: A^2 + B^2
        var expr = (tempA * tempA) + (tempB * tempB);

        // Let the GSharp runtime automatically pool memory and fuse kernels!
        using var evalResult = expr.Evaluate(workspace, null);
        // copy result into output buffer
    }
}
```

**Benefits**: Zero manual memory management, automatic kernel fusion, and built-in optimization.

### Strategy B: Writing a Custom Kernel

If your algorithm requires complex bitwise manipulation, tight loops, or conditions that cannot be expressed via standard operators (e.g., Lehmer's GCD algorithm or Montgomery Reduction), you must write a custom `[GpuKernel]`.

Inside the kernel, you are no longer dealing with `GpuBigInt`. You are manipulating raw C# `uint[]` arrays. Because you are implementing arbitrary-precision math, you must use **PTX Hardware Intrinsics** to track carry and borrow bits across 32-bit word boundaries.

```csharp
// Execution Context: G# Kernel (GPU)

using Kassyi.GSharp.Core; // Exposes Gpu Intrinsics and [GpuKernel]

public static class MyCustomMathKernels
{
    // Gpu.AddWithCarry maps directly to native NVIDIA PTX instructions (add.cc / addc)
    [GpuKernel]
    public static void MyCustomUnsignedKernel(uint[] arrayA, uint[] arrayB, uint[] result, int maxWords)
    {
        ulong carry = 0;

        // Process words from least significant to most significant
        for (int i = 0; i < maxWords; i++)
        {
            result[i] = Gpu.AddWithCarry(arrayA[i], arrayB[i], ref carry);
        }
    }
}
```

> [!TIP]
> **Extreme Parallelism**: The single-thread loop above is fine for small buffers, but for megabyte-sized numbers, you should distribute the addition across thousands of threads. Reference `GpuBigIntKernels.cu.cs` to see how GSharp implements parallel chunk-addition using `AtomicAddWithCarry`.

---

## 3. Memory Management (The Zero-Allocation Rule)

If you chose Strategy B (Custom Kernel), you must manually manage your temporary buffers.

> [!WARNING]
> **Never use naked `GpuBuffer<T>` to create intermediate scratch space during a loop.** This calls `cudaMalloc` under the hood and will instantly destroy performance and fragment GPU VRAM.

**❌ Bad: Allocating memory in a loop (Anti-Pattern)**

```csharp
// This will trigger cudaMalloc 1000 times! Extremely slow.
for (int i = 0; i < 1000; i++)
{
    using var temp = new GpuBuffer<uint>(1024); 
    // ...
}
```

**✅ Good: Hoisting Allocations and Using Context-Bound Types**
Allocate `GpuBigUInt` buffers once, outside of your hot loops, and reuse them across dispatches. These types encapsulate the underlying `GpuBuffer` and ensure sizes remain strictly compatible with the `GpuWorkspace`.

```csharp
// Execution Context: Host (CPU)

using Kassyi.GSharp.Stdlib.GpuMath;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

public static class MyCustomMath_StrategyB
{
    // ... Compute() method from above ...

    private static void DispatchUnsignedLogic(GpuWorkspace workspace, GpuBigUInt uA, GpuBigUInt uB, GpuBigUInt finalResult)
    {
        // 1. Allocate context-bound temporary buffers (do this outside loops in real apps)
        using var scratch1 = new GpuBigUInt(workspace, workspace.MaxWords);
        using var scratch2 = new GpuBigUInt(workspace, workspace.MaxWords);

        // 2. Dispatch your custom kernel via the auto-generated launcher method.
        // The GSharp Source Generator automatically injects Launch{MethodName}Ptr
        // methods into the partial <KernelClass> for any [GpuKernel]; ToProxy() passes
        // each device buffer with its word count, which the kernel sees as the array Length.
        MyCustomMathKernels.LaunchMyCustomUnsignedKernelPtr(
            uA.ToProxy(), uB.ToProxy(), finalResult.ToProxy(), workspace.MaxWords,
            gridDimX: 1, blockDimX: 1
        );
    }
}
```

---

## 4. Debugging: CPU First

A new algorithm is hard to debug inside a GPU kernel: there are no breakpoints on the device. Write it on the CPU first, then move it.

```mermaid
flowchart LR
    A["1. CPU Reference
(Implement in C#)"] --> B["2. Validate
(Unit Test on CPU)"]
    B --> C["3. Migrate to Device
(Add [GpuKernel])"]
```

1. Implement the algorithm in standard C# on the CPU, as a reference.
2. Test it on the CPU until the results are right.
3. Move it to the device and run the same tests on the GPU.

In step 3, adapt the code to the C# that device code accepts: a CPU reference may use `System.Linq` or allocate, which device code rejects ([Limitations](../01_language/05_limitations.md)). Mark the algorithm `[GpuDeviceFunction]` and call it from a `[GpuKernel]` wrapper, as in section 3. The test then calls the generated launcher (`LaunchMyCustomUnsignedKernelPtr` there), never the kernel method itself, which is [GSH0031](../03_bcl_api/diagnostics/GSH0031.md).

---

## Summary

By properly isolating the **Host-Side Sign Evaluation** from the **GPU-Side Unsigned Math**, and rigorously utilizing the `GpuWorkspace` memory pool, you can seamlessly extend GSharp's `Stdlib.Math` library with any advanced algorithm imaginable.

## See also

### BCL API > Attributes

- [Attributes](../03_bcl_api/attributes/00_index.md)
- [GpuDeviceFunctionAttribute Class (G#)](../03_bcl_api/attributes/GpuDeviceFunctionAttribute.md)

### BCL API > Math Primitives

- [Math and BitOperations](../03_bcl_api/math_primitives/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](00_index.md)
- [Advanced Math & Lazy Evaluation (Expression Trees)](07_stdlib_math_and_lazy_evaluation.md)
