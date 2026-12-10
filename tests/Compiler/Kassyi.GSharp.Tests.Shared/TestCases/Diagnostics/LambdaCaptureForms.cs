#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public partial struct CaptureCounter
{
    public int X;

    [GpuDeviceFunction]
    public void Add(int n) => X += n;
}

public struct CaptureBuffer
{
    public int First;

    public int this[int i]
    {
        get => First;
        set => First = value;
    }
}

public struct CaptureGetter
{
    public int X;

    public int P
    {
        get
        {
            X += 1;
            return X;
        }
    }
}

[InlineArray(2)]
public struct CaptureInline
{
    private int _element;
}

public partial struct CaptureDisposable : IDisposable
{
    public int S;

    [GpuDeviceFunction]
    public void Dispose() => S = 0;
}

// GSH0127: a lambda kept after the scope of a captured variable that can differ from a copy
[SkipSnapshotConsistency("Analyzer test case: LambdaCaptureDiagnosticsTests")]
public static partial class LambdaCaptureFormsKernels
{
    // Reported: written after the lambda is made
    [GpuDeviceFunction]
    public static int WrittenAfterCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            j += 1;
            k = () => j;
            j += 1000;
        }

        return k();
    }

    // Reported: a method of the struct variable changes it after the lambda is made
    [GpuDeviceFunction]
    public static int StructMutatedAfterCapture(int t)
    {
        Func<int> k = () => 0;
        CaptureCounter[] cSource = [new CaptureCounter { X = t }];
        foreach (CaptureCounter c in cSource)
        {
            k = () => c.X;
            c.Add(5);
        }

        return k();
    }

    // Reported: the lambda writes the variable
    [GpuDeviceFunction]
    public static int WrittenInLambda(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 2; i++)
        {
            int j = t + i;
            if (i == 1)
            {
                k = () => j++;
            }
        }

        return k();
    }

    // Reported: the variable of a for statement is one variable for the whole loop and changes with each iteration
    [GpuDeviceFunction]
    public static int ForVariable(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            if (i == 1)
            {
                k = () => i + t;
            }
        }

        return k();
    }

    // Silent: the delegate is outside the loop but is only called after its store, within that iteration
    [GpuDeviceFunction]
    public static int HolderOutsideCalledInIteration(int t)
    {
        Func<int> k = () => 0;
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            k = () => j;
            j += 1;
            sum += k();
        }

        return sum;
    }

    // Reported: an indexer of a struct that is not readonly writes it
    [GpuDeviceFunction]
    public static int StructIndexerSetAfterCapture(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 2; i++)
        {
            CaptureBuffer v = default;
            v[0] = t + i;
            if (i == 1)
            {
                k = () => v[0];
            }

            v[0] = 99;
        }

        return k();
    }

    // Reported: the end of the scope disposes a struct that is not readonly, which writes it
    [GpuDeviceFunction]
    public static int UsingStructVariable(int t)
    {
        Func<int> k = () => 0;
        {
            using var r = new CaptureDisposable { S = t + 5 };
            k = () => r.S;
        }

        return k();
    }

    // Reported: the argument of the call is written by the call that keeps the lambda
    [GpuDeviceFunction]
    public static int Twice(Func<int> f) => f() * 2;

    [GpuDeviceFunction]
    public static int FrozenWrittenInCreationStatement(int t)
    {
        Func<int> k = () => 0;
        {
            int acc = 1;
            acc = Twice(k = () => acc);
        }

        return k();
    }

    // Not reported: a goto enters the block again, which makes a new variable that nothing writes
    [GpuDeviceFunction]
    public static int BlockReenteredByGoto(int t)
    {
        Func<int> k = () => 0;
        int n = 0;
    Again:
        {
            int j = n++ + t;
            if (j == t)
            {
                k = () => j;
            }

            if (n < 2)
            {
                goto Again;
            }
        }

        return k();
    }

    // Reported: the lambda calls a local function that captures a variable of the iteration
    [GpuDeviceFunction]
    public static int LocalFunctionCapturingIterationLocal(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            int F() => j;
            if (i == 1)
            {
                k = () => F();
            }
        }

        return k();
    }

    // Reported: written after the lambda in the same block
    [GpuDeviceFunction]
    public static int AccumulatorWrittenAfterLambda(int t)
    {
        Func<int> k = () => 0;
        {
            int acc = t;
            k = () => acc;
            acc += 1;
        }

        return k();
    }

    // Reported: an accumulator that a later iteration writes, with the lambda made in the loop
    [GpuDeviceFunction]
    public static int AccumulatorFrozenInLoop(int t)
    {
        Func<int> k = () => 0;
        {
            int acc = 0;
            int[] eSource = [t, 1, 2];
            foreach (int e in eSource)
            {
                acc += e;
                if (e == 1)
                {
                    k = () => acc;
                }
            }
        }

        return k();
    }

    // Not reported: another lambda captures the delegate, which may run at any time, and the copy is what C# reads
    [GpuDeviceFunction]
    public static int CapturedHolderOfLambda(int t)
    {
        Func<int> k = () => 0;
        Func<int> show = () => k();
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            j += 1;
            k = () => j;
        }

        return show();
    }

    // Not reported: nothing writes the variable after its declaration
    [GpuDeviceFunction]
    public static int NeverWritten(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            k = () => e;
        }

        return k();
    }

    // Not reported: the writes are all before the lambda is made
    [GpuDeviceFunction]
    public static int WrittenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            j += 1;
            k = () => j;
        }

        return k();
    }

    // Not reported: the lambda stays in the scope of the variable
    [GpuDeviceFunction]
    public static int StaysInScope(int t)
    {
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            Func<int> k = () => j;
            j += 1;
            sum += k();
        }

        return sum;
    }

    // Not reported: the delegate and the variable are in the same scope
    [GpuDeviceFunction]
    public static int SameScope(int t)
    {
        int j = t;
        Func<int> k = () => j;
        j += 1;
        return k();
    }

    // Reported: a backward goto inside the block of the variable runs its declaration again, which writes the one
    // variable that the lambda captured, while the delegate lives after the block
    [GpuDeviceFunction]
    public static int DeclarationRunAgainByGoto(int t)
    {
        Func<int> k = () => 0;
        int n = 0;
        {
        Again:
            n += 0;
            int j = n++ + t;
            if (j == t)
            {
                k = () => j;
            }

            if (n < 2)
            {
                goto Again;
            }
        }

        return k();
    }

    // Reported: a getter of a struct that is not readonly writes the variable after the lambda is made
    [GpuDeviceFunction]
    public static int StructGetterAfterCapture(int t)
    {
        Func<int> k = () => 0;
        CaptureGetter[] source = [new CaptureGetter { X = t }];
        foreach (CaptureGetter c in source)
        {
            k = () => c.X;
            int seen = c.P;
        }

        return k();
    }

    // Reported: an element of an inline array that becomes a writable span after the lambda is made
    [GpuDeviceFunction]
    public static int InlineArrayWrittenAfterCapture(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 2; i++)
        {
            CaptureInline buffer = default;
            buffer[0] = t;
            if (i == 1)
            {
                k = () => buffer[0];
            }

            Span<int> view = buffer;
            view[0] = 5;
        }

        return k();
    }

    private static void Touch(ref Func<int> f)
    {
    }

    private static ref int Alias(in int x) => ref Unsafe.AsRef(in x);

    private static int Apply(Func<int> f) => f();

    // Reported: the holder is declared in the scope of the variable, but its reference is taken, so it may not stay
    [GpuDeviceFunction]
    public static int HolderReferenceTaken(int t)
    {
        int total = 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            Func<int> k = () => 0;
            k = () => j;
            j += 1;
            Touch(ref k);
            total += k();
        }

        return total;
    }

    // Reported: the holder is declared in the scope of the variable, but another lambda captures it
    [GpuDeviceFunction]
    public static int HolderCapturedByLambda(int t)
    {
        int total = 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            Func<int> k = () => 0;
            Func<int> show = () => k();
            k = () => j;
            j += 1;
            total += show();
        }

        return total;
    }

    // Not reported: the variable and the holder both live as long as the method, so nothing outlives the variable
    [GpuDeviceFunction]
    public static int HolderCapturedAtMethodScope(int t)
    {
        int acc = t;
        Func<int> k = () => 0;
        Func<int> show = () => k();
        k = () => acc;
        acc = 5;
        return show();
    }

    // Not reported: the same with the reference of the holder taken
    [GpuDeviceFunction]
    public static int HolderReferenceTakenAtMethodScope(int t)
    {
        int acc = t;
        Func<int> k = () => 0;
        k = () => acc;
        Touch(ref k);
        acc = 5;
        return k();
    }

    // Reported: a callee that returns the reference of an in argument writes the variable after the lambda is made
    [GpuDeviceFunction]
    public static int AliasWrittenAfterCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int v = e;
            k = () => v;
            Alias(in v) = 7;
        }

        return k();
    }

    // Reported: Unsafe.AsRef writes the variable through the reference of an in argument
    [GpuDeviceFunction]
    public static int UnsafeAsRefAfterCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int v = e;
            k = () => v;
            Unsafe.AsRef(in v) = 7;
        }

        return k();
    }

    // Reported: a goto case runs the declaration of a variable of the switch again, which writes the one variable
    // that the lambda captured
    [GpuDeviceFunction]
    public static int GotoCaseRunsDeclarationAgain(int t)
    {
        Func<int> k = () => 0;
        int n = 0;
        switch (t)
        {
            case 0:
                int j = n++ + t;
                if (n == 1)
                {
                    k = () => j;
                    goto case 0;
                }

                break;
        }

        return k();
    }

    // Not reported: a delegate that is passed to a call does not outlive the iteration
    [GpuDeviceFunction]
    public static int DelegatePassedAsArgument(int t)
    {
        int total = 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            total += Apply(() => j);
            j += 1;
        }

        return total;
    }

    // GSH0004, not GSH0127: a device function cannot return a delegate that captures its parameter
    [GpuDeviceFunction]
    public static Func<int> ReturnsParameterCapture(CaptureWide b) => () => b.A;
}

public partial struct CaptureWide
{
    public int A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P;
}

// Reported: an accessor that is GPU code is checked like a method
public partial struct CaptureAccessorHolder
{
    public int Seed;

    public int Value
    {
        [GpuDeviceFunction]
        get
        {
            Func<int> k = () => 0;
            int[] eSource = [Seed, 1];
            foreach (int e in eSource)
            {
                int j = e;
                k = () => j;
                j += 1000;
            }

            return k();
        }
    }
}

public partial struct CaptureExplicitDisposable : IDisposable
{
    public int S;

    [GpuDeviceFunction]
    void IDisposable.Dispose() => S = 0;
}

// Reported: an explicit implementation of IDisposable.Dispose writes the using variable at the end of its block
[SkipSnapshotConsistency("Analyzer test case: LambdaCaptureDiagnosticsTests")]
public static partial class LambdaCaptureExplicitDisposeKernels
{
    [GpuDeviceFunction]
    public static int ExplicitDisposeAfterCapture(int t)
    {
        Func<int> k = () => 0;
        {
            using var r = new CaptureExplicitDisposable { S = t };
            k = () => r.S;
        }

        return k();
    }
}


public partial struct CaptureOperatorHolder
{
    public int Seed;

    // Reported: an operator that is GPU code is checked like a method
    [GpuDeviceFunction]
    public static CaptureOperatorHolder operator +(CaptureOperatorHolder a, CaptureOperatorHolder b)
    {
        Func<int> k = () => 0;
        int[] eSource = [a.Seed, b.Seed];
        foreach (int e in eSource)
        {
            int j = e;
            k = () => j;
            j += 1000;
        }

        return new CaptureOperatorHolder { Seed = k() };
    }
}

public partial struct CaptureGenericHolder<T>
{
    private T _f;

    [GpuDeviceFunction]
    public void Set(T f) => _f = f;

    [GpuDeviceFunction]
    public T Get() => _f;
}

[SkipSnapshotConsistency("Analyzer test case: LambdaCaptureDiagnosticsTests")]
public static partial class LambdaCaptureLeavingKernels
{
    private static ref int Alias(in int x) => ref Unsafe.AsRef(in x);

    // Reported: a delegate stored in an out parameter leaves the member, so the variable it captures cannot be shared
    [GpuDeviceFunction]
    public static void MakeOut(int t, out Func<int> f)
    {
        int acc = t;
        f = () => acc;
        acc = 5;
    }

    // Reported: the same through a ref parameter
    [GpuDeviceFunction]
    public static void MakeRef(int t, ref Func<int> f)
    {
        int acc = t;
        f = () => acc;
        acc = 5;
    }

    // Reported: the reference of the variable is taken into a ref local by a call that passes it as an implicit in
    // argument, and the ref local writes the variable after the lambda is made
    [GpuDeviceFunction]
    public static int RefLocalWrittenAfterCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int v = e;
            ref int r = ref Alias(v);
            k = () => v;
            r = 7;
        }

        return k();
    }

    // GSH0078, not GSH0127: a struct with a delegate field cannot be laid out on the device, so a delegate cannot be
    // kept in a struct that a call receives as its implicit reference
    [GpuDeviceFunction]
    public static int GenericHolderKeepsDelegate(int t)
    {
        CaptureGenericHolder<Func<int>> h = default;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            h.Set(() => j);
            j += 1;
        }

        return h.Get()();
    }
}

public static class LambdaCaptureReferenceHelpers
{
    public static ref int Pass(ref int value) => ref value;
}

// GSH0127: a reference to the variable that is taken before the lambda is made can write it after
[SkipSnapshotConsistency("Analyzer test case: LambdaCaptureDiagnosticsTests")]
public static partial class LambdaCaptureReferenceKernels
{
    // Reported: a ref local that was taken before the lambda writes the variable after it
    [GpuDeviceFunction]
    public static int RefLocalTakenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        {
            int x = t;
            ref int r = ref x;
            k = () => x;
            r = 100 + t;
        }

        return k();
    }

    // Reported: the same through a ref to a field of a struct variable
    [GpuDeviceFunction]
    public static int RefFieldTakenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        {
            CaptureCounter s = default;
            s.X = t;
            ref int f = ref s.X;
            k = () => s.X;
            f = 200 + t;
        }

        return k();
    }

    // Reported: a ref local of a ref local writes the variable
    [GpuDeviceFunction]
    public static int RefOfRefLocalTakenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        {
            int x = t;
            ref int r = ref x;
            ref int q = ref r;
            k = () => x;
            q = 300 + t;
        }

        return k();
    }

    // Reported: a call that returns the reference it receives hands out a reference that the analysis does not follow
    [GpuDeviceFunction]
    public static int RefReturnedByCallTakenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        {
            int x = t;
            ref int r = ref LambdaCaptureReferenceHelpers.Pass(ref x);
            k = () => x;
            r = 400 + t;
        }

        return k();
    }

    // Reported: the variable is written through the ref local, in a loop that runs after the lambda is made
    [GpuDeviceFunction]
    public static int RefLocalWrittenInLoopAfterCapture(int t)
    {
        Func<int> k = () => 0;
        {
            int x = t;
            ref int r = ref x;
            k = () => x;
            for (int i = 0; i < 2; i++)
            {
                r += i;
            }
        }

        return k();
    }

    // Reported: the local function is written in front of its first use, above the write, and the delegate is made so
    [GpuDeviceFunction]
    public static int LocalFunctionConvertedBeforeDeclaration(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = 10 + t + i;
            if (i == 1)
            {
                k = F;
            }

            j += 100;

            int F() => j;
        }

        return k();
    }

    // Reported: the call above the declaration writes the local function in front of the write
    [GpuDeviceFunction]
    public static int LocalFunctionCalledBeforeDeclaration(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = 10 + t + i;
            int early = F();
            j += 100 + early * 0;
            if (i == 1)
            {
                k = F;
            }

            int F() => j;
        }

        return k();
    }

    // Reported: the delegate is called before the iteration stores it, so it can call the closure of the one before
    [GpuDeviceFunction]
    public static int HolderCalledBeforeStore(int t)
    {
        Func<int> k = () => 0;
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            sum += k();
            int j = t + i;
            k = () => j;
            j += 1;
        }

        return sum;
    }

    // Reported: the delegate is called after the loop, where the variable of the last iteration ended
    [GpuDeviceFunction]
    public static int HolderCalledAfterScope(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            k = () => j;
            j += 1;
        }

        return k();
    }

    // Reported: another lambda captures the delegate, and can call it after the iteration
    [GpuDeviceFunction]
    public static int HolderCapturedByAnotherLambda(int t)
    {
        Func<int> k = () => 0;
        Func<int> g = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            k = () => j;
            g = () => k();
            j += 1;
        }

        return g();
    }
}
