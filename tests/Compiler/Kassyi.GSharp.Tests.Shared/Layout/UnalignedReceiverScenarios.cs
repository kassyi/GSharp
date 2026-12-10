#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// The calls of <see cref="UnalignedReceiverKernels"/> on a struct that lies at an offset its alignment does not divide,
/// with the values C# computes: each scenario launches its kernel through the runner it is given (the build's own
/// path, or the managed fallback) and checks the result. The expected values are written out, not computed by the same
/// C#, so that a path that agrees with a wrong oracle still fails.
/// </summary>
internal static class UnalignedReceiverScenarios
{
    /// <summary>The names of the scenarios.</summary>
    public static TheoryData<string> Names =>
    [
        nameof(Getter),
        nameof(Method),
        nameof(Setter),
        nameof(MutatingMethod),
        nameof(ArgumentWritesReceiver),
        nameof(ChangeSeenAfterCall),
        nameof(ReceiverFoundOnce),
        nameof(PerThread),
        nameof(LocalReceiver),
        nameof(ReferenceReceiver),
        nameof(OwnMember),
        nameof(NestedPacked),
        nameof(AlignedInsideUnaligned),
        nameof(PropertyChain),
        nameof(CompoundProperty),
        nameof(CompoundReadOnlyGetter),
        nameof(ConstMember),
        nameof(DeconstructionSetter),
        nameof(ExtensionReceiver),
        nameof(MutatingGetter),
        nameof(ReadOnlyMember),
        nameof(PackTwo),
        nameof(PaddedMember),
        nameof(AddressPlain),
        nameof(WriteAfterStore),
        nameof(AlignedControl),
        nameof(SeparateMemoryArgument),
    ];

    /// <summary>Runs the scenario <paramref name="name"/>, launching its kernel with <paramref name="run"/>.</summary>
    public static void Run(string name, Action<Action> run)
    {
        switch (name)
        {
            case nameof(Getter):
                Getter(run);
                break;
            case nameof(Method):
                Method(run);
                break;
            case nameof(Setter):
                Setter(run);
                break;
            case nameof(MutatingMethod):
                MutatingMethod(run);
                break;
            case nameof(ArgumentWritesReceiver):
                ArgumentWritesReceiver(run);
                break;
            case nameof(ChangeSeenAfterCall):
                ChangeSeenAfterCall(run);
                break;
            case nameof(ReceiverFoundOnce):
                ReceiverFoundOnce(run);
                break;
            case nameof(PerThread):
                PerThread(run);
                break;
            case nameof(LocalReceiver):
                LocalReceiver(run);
                break;
            case nameof(ReferenceReceiver):
                ReferenceReceiver(run);
                break;
            case nameof(OwnMember):
                OwnMember(run);
                break;
            case nameof(NestedPacked):
                NestedPacked(run);
                break;
            case nameof(AlignedInsideUnaligned):
                AlignedInsideUnaligned(run);
                break;
            case nameof(PropertyChain):
                PropertyChain(run);
                break;
            case nameof(CompoundProperty):
                CompoundProperty(run);
                break;
            case nameof(CompoundReadOnlyGetter):
                CompoundReadOnlyGetter(run);
                break;
            case nameof(ConstMember):
                ConstMember(run);
                break;
            case nameof(DeconstructionSetter):
                DeconstructionSetter(run);
                break;
            case nameof(ExtensionReceiver):
                ExtensionReceiver(run);
                break;
            case nameof(MutatingGetter):
                MutatingGetter(run);
                break;
            case nameof(ReadOnlyMember):
                ReadOnlyMember(run);
                break;
            case nameof(PackTwo):
                PackTwo(run);
                break;
            case nameof(PaddedMember):
                PaddedMember(run);
                break;
            case nameof(AddressPlain):
                AddressPlain(run);
                break;
            case nameof(WriteAfterStore):
                WriteAfterStore(run);
                break;
            case nameof(AlignedControl):
                AlignedControl(run);
                break;
            case nameof(SeparateMemoryArgument):
                SeparateMemoryArgument(run);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "No such scenario.");
        }
    }

    /// <summary>
    /// The call on the unaligned struct and the same call on an aligned one both change X and then throw: the change
    /// made before the exception is seen the same way in both, as C# leaves it in the struct itself. Returns the X of
    /// the unaligned struct.
    /// </summary>
    /// <remarks>
    /// Run on the CPU paths only: on CUDA a failing check ends the thread with <c>exit</c>, which skips the store back
    /// of a check inside the called member, as it skips the <c>Dispose</c> of a <c>using</c> around such a call.
    /// </remarks>
    public static int ThrowAfterChange(Action<Action> run)
    {
        var d = NewOuters();
        var a = new[] { new AlignedInPacked { A = 3, Inner = new UnalignedInner { X = 21, Y = 7 } } };
        var r = new int[2];
        Assert.Throws<DivideByZeroException>(() =>
            run(() => UnalignedReceiverKernels.LaunchThrowAfterChangeKernel(d, a, r, 0, blockDimX: 2)));
        Assert.Equal(a[0].Inner.X, d[0].Inner.X);
        Assert.Equal((0xA0, 7), (d[0].A, d[0].Inner.Y));
        return d[0].Inner.X;
    }

    /// <summary>Runs <paramref name="launch"/> on the path of the test build.</summary>
    public static void RunDirect(Action launch) => launch();

    /// <summary><c>count</c> outer structs with <c>Inner.X = 21</c> and <c>Inner.Y = 7</c>.</summary>
    public static UnalignedOuter[] NewOuters(int count = 1) =>
        Enumerable.Range(0, count)
            .Select(static i => new UnalignedOuter { A = (byte)(0xA0 + i), Inner = new UnalignedInner { X = 21, Y = 7 } })
            .ToArray();

    private static void Getter(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchGetterKernel(d, r, blockDimX: 1));
        Assert.Equal(42, r[0]);
        Assert.Equal((0xA0, 21, 7), (d[0].A, d[0].Inner.X, d[0].Inner.Y));
    }

    private static void Method(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchMethodKernel(d, r, blockDimX: 1));
        Assert.Equal(25, r[0]);
    }

    private static void Setter(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchSetterKernel(d, r, blockDimX: 1));
        Assert.Equal(10, r[0]);
        Assert.Equal((0xA0, 10, 7), (d[0].A, d[0].Inner.X, d[0].Inner.Y));
    }

    private static void MutatingMethod(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchMutatingMethodKernel(d, r, blockDimX: 1));
        Assert.Equal(22, r[0]);
        Assert.Equal((0xA0, 22, 7), (d[0].A, d[0].Inner.X, d[0].Inner.Y));
    }

    // The argument writes X = 5 before the call reads it: 5 + 5, not 21 + 5
    private static void ArgumentWritesReceiver(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchArgumentWritesReceiverKernel(d, r, blockDimX: 1));
        Assert.Equal(10, r[0]);
        Assert.Equal(5, d[0].Inner.X);
    }

    // BumpGet() is 22, and the X read after it is 22: 220 + 22
    private static void ChangeSeenAfterCall(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchChangeSeenAfterCallKernel(d, r, blockDimX: 1));
        Assert.Equal(242, r[0]);
        Assert.Equal(22, d[0].Inner.X);
    }

    private static void ReceiverFoundOnce(Action<Action> run)
    {
        var d = NewOuters(4);
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchReceiverFoundOnceKernel(d, r, blockDimX: 1));
        Assert.Equal(3, r[0]);
        Assert.Equal([21, 22, 10, 21], d.Select(static o => o.Inner.X));
        Assert.Equal([0xA0, 0xA1, 0xA2, 0xA3], d.Select(static o => (int)o.A));
    }

    private static void PerThread(Action<Action> run)
    {
        const int Count = 32;
        var d = Enumerable.Range(0, Count)
            .Select(static i => new UnalignedOuter { A = (byte)i, Inner = new UnalignedInner { X = 10 * i, Y = -1 } })
            .ToArray();
        run(() => UnalignedReceiverKernels.LaunchPerThreadKernel(d, blockDimX: Count));
        Assert.Equal(Enumerable.Range(0, Count).Select(static i => 10 * i + 1), d.Select(static o => o.Inner.X));
        Assert.Equal(Enumerable.Range(0, Count).Select(static i => 11 * i + 1), d.Select(static o => o.Inner.Y));
        Assert.Equal(Enumerable.Range(0, Count), d.Select(static o => (int)o.A));
    }

    private static void LocalReceiver(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchLocalReceiverKernel(d, r, blockDimX: 1));
        Assert.Equal(44, r[0]);
        Assert.Equal(22, d[0].Inner.X);
    }

    // A ref parameter and a ref local each bump once; through the in parameter, Bump and Counted change copies:
    // r[0] reads X = 23, r[1] = Twice + Counted = 46 + 23, and Y stays 7
    private static void ReferenceReceiver(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[2];
        run(() => UnalignedReceiverKernels.LaunchReferenceReceiverKernel(d, r, blockDimX: 1));
        Assert.Equal([23, 69], r);
        Assert.Equal((23, 7), (d[0].Inner.X, d[0].Inner.Y));
    }

    private static void OwnMember(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchOwnMemberKernel(d, r, blockDimX: 1));
        Assert.Equal(46, r[0]);
        Assert.Equal(23, d[0].Inner.X);
    }

    private static void NestedPacked(Action<Action> run)
    {
        var d = new[]
        {
            new UnalignedNested
            {
                A = 1,
                Middle = new UnalignedMiddle { B = 2, Inner = new UnalignedInner { X = 21, Y = 7 } },
            },
        };
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchNestedPackedKernel(d, r, blockDimX: 1));
        Assert.Equal(44, r[0]);
        Assert.Equal((1, 2, 22, 7), (d[0].A, d[0].Middle.B, d[0].Middle.Inner.X, d[0].Middle.Inner.Y));
    }

    private static void AlignedInsideUnaligned(Action<Action> run)
    {
        var d = new[]
        {
            new UnalignedDeep
            {
                A = 1,
                Holder = new UnalignedHolder { K = 5, Inner = new UnalignedInner { X = 21, Y = 7 } },
            },
        };
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchAlignedInsideUnalignedKernel(d, r, blockDimX: 1));
        Assert.Equal(27, r[0]);
        Assert.Equal((1, 5, 22, 7), (d[0].A, d[0].Holder.K, d[0].Holder.Inner.X, d[0].Holder.Inner.Y));
    }

    private static void PropertyChain(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchPropertyChainKernel(d, r, blockDimX: 1));
        Assert.Equal(28, r[0]);
    }

    // Scaled += 3: 66 (X = 22); ++Scaled: 67 (X = 22); Scaled++: 66 (X = 22); Scaled = 60: 60 (X = 20)
    private static void CompoundProperty(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[4];
        run(() => UnalignedReceiverKernels.LaunchCompoundPropertyKernel(d, r, blockDimX: 1));
        Assert.Equal([67, 66, 60, 20], r);
        Assert.Equal((0xA0, 20, 7), (d[0].A, d[0].Inner.X, d[0].Inner.Y));
    }

    // The getter writes nothing, so a plan made for it would not store back; the setter's change must still be stored
    private static void CompoundReadOnlyGetter(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[4];
        run(() => UnalignedReceiverKernels.LaunchCompoundReadOnlyGetterKernel(d, r, blockDimX: 1));
        Assert.Equal([67, 66, 60, 20], r);
        Assert.Equal((0xA0, 20, 7), (d[0].A, d[0].Inner.X, d[0].Inner.Y));
    }

    // A struct with a [GpuReadOnly] member, which is const on the device: the copy is made without a default constructor
    private static void ConstMember(Action<Action> run)
    {
        var d = new[] { new UnalignedConstOuter { A = 0xA0, Inner = new UnalignedConstInner { Step = 3, X = 10 } } };
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchConstMemberKernel(d, r, blockDimX: 1));
        Assert.Equal(16, r[0]);
        Assert.Equal((0xA0, 3, 13), (d[0].A, d[0].Inner.Step, d[0].Inner.X));
    }

    private static void DeconstructionSetter(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchDeconstructionSetterKernel(d, r, blockDimX: 1));
        Assert.Equal(11, r[0]);
        Assert.Equal(10, d[0].Inner.X);
    }

    private static void ExtensionReceiver(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchExtensionReceiverKernel(d, r, blockDimX: 1));
        Assert.Equal(122, r[0]);
        Assert.Equal(22, d[0].Inner.X);
    }

    // The getter returns X and increments Y in the struct itself
    private static void MutatingGetter(Action<Action> run)
    {
        var d = NewOuters();
        var r = new int[2];
        run(() => UnalignedReceiverKernels.LaunchMutatingGetterKernel(d, r, blockDimX: 1));
        Assert.Equal([21, 8], r);
        Assert.Equal((21, 8), (d[0].Inner.X, d[0].Inner.Y));
    }

    private static void ReadOnlyMember(Action<Action> run)
    {
        var h = new[] { new UnalignedFrozenHolder { A = 1, Frozen = new UnalignedFrozen(4) } };
        var d = NewOuters();
        var r = new int[2];
        run(() => UnalignedReceiverKernels.LaunchReadOnlyMemberKernel(h, d, r, blockDimX: 1));
        Assert.Equal([13, 28], r);
    }

    private static void PackTwo(Action<Action> run)
    {
        var d = new[] { new UnalignedPackTwo { S = -2, Inner = new UnalignedInner { X = 21, Y = 7 } } };
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchPackTwoKernel(d, r, blockDimX: 1));
        Assert.Equal(22, r[0]);
        Assert.Equal((-2, 22, 7), (d[0].S, d[0].Inner.X, d[0].Inner.Y));
    }

    // The padding bytes of Inner (offsets 2 to 4 of the outer struct) hold 0xAB before the call and after it: the copy
    // stores back only the bytes the call changed
    private static void PaddedMember(Action<Action> run)
    {
        var d = new UnalignedPaddedOuter[1];
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(d.AsSpan()).Fill(0xAB);
        d[0].A = 1;
        d[0].Inner.B = 2;
        d[0].Inner.I = 0x01020304;
        run(() => UnalignedReceiverKernels.LaunchPaddedMemberKernel(d, blockDimX: 1));
        Assert.Equal((1, 5, 0x01020304), (d[0].A, d[0].Inner.B, d[0].Inner.I));
        Assert.Equal([0xAB, 0xAB, 0xAB], System.Runtime.InteropServices.MemoryMarshal.AsBytes(d.AsSpan()).Slice(2, 3).ToArray());
    }

    // Address = 9 keeps 9 in Saved and leaves X; on CUDA it is called on a copy, as the setter takes no address
    private static void AddressPlain(Action<Action> run)
    {
        var d = new[] { new UnalignedAddressedOuter { A = 0xA0, Inner = new UnalignedAddressed { X = 5, Saved = 3 } } };
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchAddressPlainKernel(d, r, blockDimX: 1));
        Assert.Equal(5, r[0]);
        Assert.Equal((0xA0, 5, 9L), (d[0].A, d[0].Inner.X, d[0].Inner.Saved));
    }

    // Bump makes X 22 and X = 5 follows it: 5. Mirrored += 10 reads 21 (Y = 8), then sets Y and X to 31: a second
    // store of the getter's change would put Y back to 8
    private static void WriteAfterStore(Action<Action> run)
    {
        var d = NewOuters(2);
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchWriteAfterStoreKernel(d, r, blockDimX: 1));
        Assert.Equal(5, r[0]);
        Assert.Equal((5, 7), (d[0].Inner.X, d[0].Inner.Y));
        Assert.Equal((31, 31), (d[1].Inner.X, d[1].Inner.Y));
    }

    private static void AlignedControl(Action<Action> run)
    {
        var d = new[] { new AlignedInPacked { A = 3, Inner = new UnalignedInner { X = 21, Y = 7 } } };
        var r = new int[1];
        run(() => UnalignedReceiverKernels.LaunchAlignedControlKernel(d, r, blockDimX: 1));
        Assert.Equal(22, r[0]);
        Assert.Equal((3, 22, 7), (d[0].A, d[0].Inner.X, d[0].Inner.Y));
    }

    // Absorb(in other) adds d[1].Inner.X = 3, AddFirst(r) adds r[0] = 5: 21 + 3 + 5
    private static void SeparateMemoryArgument(Action<Action> run)
    {
        var d = NewOuters(2);
        d[1].Inner.X = 3;
        var r = new[] { 5 };
        run(() => UnalignedReceiverKernels.LaunchSeparateMemoryArgumentKernel(d, r, blockDimX: 1));
        Assert.Equal(29, r[0]);
        Assert.Equal((29, 3), (d[0].Inner.X, d[1].Inner.X));
    }
}
