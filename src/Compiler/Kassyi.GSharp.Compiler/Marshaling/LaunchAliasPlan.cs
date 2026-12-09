namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Which arguments of a launch the launcher compares by address for overlaps (<c>HostAliasGroups</c> of the runtime),
/// and the copy directions of each: the slices, spans and segments, the <c>ref</c> and <c>out</c> scalars and structs,
/// and every <c>T[]</c> beside them. <see cref="AliasGroupEmitter"/> writes it.
/// </summary>
/// <remarks>
/// In C# two slices of one array, an element passed by <c>ref</c> and its array, or one variable passed to two
/// <c>ref</c> parameters are one memory (#857, #1061). <see cref="ArraySharingPlan"/> compares <c>T[]</c> arguments by
/// identity only, which covers whole arrays; a launch with no other candidate needs no comparison by address and keeps
/// the launcher as it was. Arguments whose elements are converted between the host and the device layout carry the
/// number of their element type (<see cref="Conversions"/>), so that a group of them is converted as a whole.
/// </remarks>
internal readonly struct LaunchAliasPlan
{
    // HostAliasGroups traits
    internal const byte CopiesIn = 1;
    internal const byte CopiesBack = 2;
    internal const byte ReadOnly = 4;
    internal const byte WholeArray = 8;
    internal const byte SpanView = 16;

    private LaunchAliasPlan(ImmutableArray<int> candidates, ImmutableArray<byte> traits,
        ImmutableArray<AliasRange> ranges, ImmutableArray<AliasConversion> conversions,
        ImmutableArray<int> heldSources, bool checksAlignmentOnly)
    {
        ChecksAlignmentOnly = checksAlignmentOnly;
        Candidates = candidates;
        Traits = traits;
        Ranges = ranges;
        Conversions = conversions;
        HeldSources = heldSources;
    }

    /// <summary>
    /// The parameters whose struct, or elements that are structs, hold arrays in fields
    /// (<see cref="KernelParameterShape.HeldArraysMethodName"/>), when the launcher compares those arrays by address
    /// with its other arguments; empty otherwise.
    /// </summary>
    public ImmutableArray<int> HeldSources { get; }

    /// <summary>Whether the launcher compares the arrays that struct arguments hold.</summary>
    public bool HasHeldArrays => !HeldSources.IsDefaultOrEmpty;

    /// <summary>The parameters that the launcher compares, in parameter order; empty when it compares none.</summary>
    public ImmutableArray<int> Candidates { get; }

    /// <summary>The <c>HostAliasGroups</c> traits of each candidate.</summary>
    public ImmutableArray<byte> Traits { get; }

    /// <summary>The pins and ranges of the candidates, in the order of <see cref="Candidates"/>.</summary>
    public ImmutableArray<AliasRange> Ranges { get; }

    /// <summary>The converted element types among the candidates, one per type.</summary>
    public ImmutableArray<AliasConversion> Conversions { get; }

    /// <summary>
    /// CPU: whether the launcher compares its arguments only to throw for an overlap that no CUDA address aligns
    /// (<c>HostAliasGroups.ThrowIfNoDeviceAlignment</c>): no argument takes a copy, a shadow or a held array, so the
    /// kernel uses the caller's memory and no group is kept.
    /// </summary>
    public bool ChecksAlignmentOnly { get; }

    /// <summary>Whether the launcher compares any arguments or held arrays/views.</summary>
    public bool IsActive => !Candidates.IsDefaultOrEmpty || HasHeldArrays;

    /// <summary>Whether a candidate's elements are converted, so that its group may be converted as a whole.</summary>
    public bool HasConversions => !Conversions.IsDefaultOrEmpty;

    /// <summary>The plan of the CUDA launcher that copies arguments; the <c>IntPtr</c> one copies nothing.</summary>
    public static LaunchAliasPlan ForCuda(in ArraySharingPlan sharing, bool isDevicePtr)
    {
        var parameters = sharing.Parameters;
        if (isDevicePtr || !HasPartialCandidate(parameters))
        {
            return default;
        }

        var builder = new Builder(parameters, HostDialects.Cuda);
        for (var i = 0; i < parameters.Length; i++)
        {
            var shape = parameters[i];
            if (IsCandidate(shape))
            {
                var copiesIn = shape.IsArray ? sharing.CopiesIn(i) : shape.RefKind != RefKind.Out;
                var copiesBack = shape.IsArray ? sharing.CopiesBack(i) : !shape.IsInReference;
                builder.Add(i, GetTraits(shape, copiesIn, copiesBack, spanView: false));
            }
        }

        return builder.ToPlan();
    }

    /// <summary>
    /// The plan of the CPU launcher, which hands the kernel the caller's memory except the copies of <c>[In]</c>
    /// arguments (<see cref="ArraySharingPlan.NeedsKernelCopy"/>) and the shadows of converted elements: an <c>[In]</c>
    /// or read-only argument is copied in only, any other one is the caller's memory, read and written. Any launch
    /// with a partial candidate is still compared so that overlapping arguments that no device address aligns throw
    /// <see cref="NotSupportedException"/> on the CPU paths as on CUDA.
    /// </summary>
    public static LaunchAliasPlan ForCpu(in ArraySharingPlan sharing)
    {
        var parameters = sharing.Parameters;
        if (!HasPartialCandidate(parameters))
        {
            return default;
        }

        var copies = false;
        var builder = new Builder(parameters, HostDialects.Cpu);
        for (var i = 0; i < parameters.Length; i++)
        {
            var shape = parameters[i];
            if (!IsCandidate(shape))
            {
                continue;
            }

            var readOnly = shape.IsArray && (sharing.NeedsKernelCopy(i) || shape.IsReadOnlyContainer);
            var spanView = shape.Container is ArrayContainerKind.Span or ArrayContainerKind.ReadOnlySpan;
            // An out struct that holds arrays is compared as well: it keeps the caller's value when another argument
            // refers to the same variable (#1841) and is cleared otherwise, which only the groups can tell
            copies |= IsConverted(shape, HostDialects.Cpu) || (shape.IsArray && sharing.NeedsKernelCopy(i)) ||
                shape.HeldArraysMethodName is not null || (shape.RefKind == RefKind.Out && shape.HasArrayFields);
            builder.Add(i, GetTraits(shape, copiesIn: true, copiesBack: !readOnly && !shape.IsInReference, spanView));
        }

        return builder.ToPlan(checksAlignmentOnly: !copies && GetHeldSources(parameters).IsEmpty);
    }

    /// <summary>The candidate number of parameter <paramref name="parameterIndex"/>, or -1.</summary>
    public int MemberIndexOf(int parameterIndex) =>
        IsActive && !ChecksAlignmentOnly ? Candidates.IndexOf(parameterIndex) : -1;

    /// <summary>Whether parameter <paramref name="parameterIndex"/> is a candidate of converted elements.</summary>
    public bool IsConvertedMember(int parameterIndex) =>
        MemberIndexOf(parameterIndex) is var index and >= 0 && Ranges[index].ConversionKey != 0;

    /// <summary>
    /// CPU: whether parameter <paramref name="parameterIndex"/> can take the copy of its group: a member that is copied
    /// in only (<c>[In]</c> or read-only), the only kind whose group may be all <c>[In]</c>.
    /// </summary>
    public bool MayTakeGroupCopy(int parameterIndex)
    {
        var index = MemberIndexOf(parameterIndex);
        return index >= 0 && (Traits[index] & (CopiesIn | CopiesBack)) == CopiesIn;
    }

    // [WHY] Without a slice, a by-reference argument, or a struct holding view fields, only T[] arguments can share
    // memory, and two of them overlap only when they are one array, which ArraySharingPlan already compares by
    // identity
    // [WHY] A slice or a by-reference argument beside a struct that holds arrays is compared with those arrays (#1849),
    // and a view held by a struct field has no array identity, so it is compared whenever another candidate, another
    // held-array source, or a second array-like inside the same struct is present
    private static bool HasPartialCandidate(EquatableArray<KernelParameterShape> parameters)
    {
        var candidateCount = parameters
            .AsStackEnumerable()
            .Count(static shape => IsCandidate(shape));
        var heldSources = GetHeldSources(parameters);
        if (parameters
                .AsStackEnumerable()
                .Any(static shape => IsCandidate(shape) && !shape.IsSharableArray) &&
            (candidateCount > 1 || !heldSources.IsEmpty))
        {
            return true;
        }

        return heldSources
                   .AsStackEnumerable()
                   .Any(parameters, static (index, ps) => ps[index].HoldsViewFields) &&
               (candidateCount >= 1 ||
                heldSources.Length >= 2 ||
                heldSources
                    .AsStackEnumerable()
                    .Any(parameters, static (index, ps) => ps[index].HoldsSeveralArrayLikes));
    }

    // The parameters that hold arrays in the fields of their structs
    // [WHY] An out struct is cleared before the kernel reads it (#1841), so its arrays are not held. A read-only
    // container (ImmutableArray, ReadOnlySpan) is walked through a ref to each element that Unsafe.AsRef makes
    private static ImmutableArray<int> GetHeldSources(EquatableArray<KernelParameterShape> parameters)
    {
        var sources = ImmutableArray.CreateBuilder<int>();
        parameters
            .AsStackEnumerable()
            .Where(static shape => shape.HeldArraysMethodName is not null && shape.RefKind != RefKind.Out)
            .Select(static shape => shape.Ordinal)
            .AddTo(sources);
        return sources.ToImmutable();
    }

    // An array-like argument passed by value or by ref / out (the launcher passes its array as a value or through a
    // slot), or a scalar or struct passed by ref / out
    private static bool IsCandidate(in KernelParameterShape shape) =>
        shape.IsArray ? !shape.IsInReference : shape.IsByRef;

    // An array of elements, or a struct by reference, that the launcher of the dialect converts through a shadow
    private static bool IsConverted(in KernelParameterShape shape, ITranspilerDialect dialect) =>
        dialect.IsCuda
            ? shape.IsCudaConvertedArray ||
                (shape.IsCustomStruct && (!shape.Cuda.IsIdenticalStruct || shape.HasArrayFields))
            : shape.IsCpuConvertedArray || shape.IsCpuConvertedStruct;

    // [WHY] ReadOnly is what the kernel cannot write through (a read-only container, an in argument), not the absence of
    // CopiesBack: an [In] Span<T> is not copied back either, and the kernel writes it. A kernel that pins the argument or
    // takes its address can write through the pointer (fixed (int* p = readOnlySpan) { p[1] = 99; }), so it is a writer
    private static byte GetTraits(in KernelParameterShape shape, bool copiesIn, bool copiesBack, bool spanView)
    {
        var traits = 0;
        traits |= (shape.IsReadOnlyContainer || shape.IsInReference) && !shape.PointerEscapes ? ReadOnly : 0;
        traits |= copiesIn ? CopiesIn : 0;
        traits |= copiesBack ? CopiesBack : 0;
        traits |= shape.IsSharableArray ? WholeArray : 0;
        traits |= spanView ? SpanView : 0;
        return (byte)traits;
    }

    // Collects the candidates with their ranges and numbers the converted element types in the order they appear
    private sealed class Builder(EquatableArray<KernelParameterShape> parameters, ITranspilerDialect dialect)
    {
        private readonly ImmutableArray<int>.Builder _candidates = ImmutableArray.CreateBuilder<int>();
        private readonly ImmutableArray<byte>.Builder _traits = ImmutableArray.CreateBuilder<byte>();
        private readonly ImmutableArray<AliasRange>.Builder _ranges = ImmutableArray.CreateBuilder<AliasRange>();
        private readonly ImmutableArray<AliasConversion>.Builder _conversions =
            ImmutableArray.CreateBuilder<AliasConversion>();

        public void Add(int index, byte traits)
        {
            var shape = parameters[index];
            var element = GetElement(shape);
            var pinned = KernelHostNames.GetLocal(LauncherLocal.AliasPinned, shape);
            _candidates.Add(index);
            _traits.Add(traits);
            _ranges.Add(shape.IsArray
                ? AliasRange.ForArray(pinned, shape.SpanExpression, shape.LengthExpression, element, traits, shape.Name)
                : AliasRange.ForReference(pinned, shape.ReferenceExpression, element, traits, shape.Name));
        }

        public LaunchAliasPlan ToPlan(bool checksAlignmentOnly = false) =>
            new(_candidates.ToImmutable(), _traits.ToImmutable(), _ranges.ToImmutable(), _conversions.ToImmutable(),
                GetHeldSources(parameters), checksAlignmentOnly);

        private AliasElement GetElement(in KernelParameterShape shape)
        {
            var host = shape.IsArray ? ConvertedArrayEmitter.GetElementTypeName(shape) : shape.TypeName;
            var alignment = dialect.IsCuda ? shape.CudaAliasAlignment : shape.CpuAliasAlignment;
            var deviceAlignment = IsConverted(shape, HostDialects.Cuda) ? -1 : shape.CudaAliasAlignment;
            if (!IsConverted(shape, dialect))
            {
                return AliasElement.Raw(host, alignment, deviceAlignment);
            }

            var conversion = GetConversion(shape, host);
            return new AliasElement(host, conversion.ShadowType, alignment, deviceAlignment, conversion.Key);
        }

        // The conversion of the element type of <shape>, numbered on its first use
        private AliasConversion GetConversion(in KernelParameterShape shape, string host)
        {
            foreach (var conversion in _conversions)
            {
                if (conversion.HostType == host)
                {
                    return conversion;
                }
            }

            var added = CreateConversion(shape, host, _conversions.Count + 1);
            _conversions.Add(added);
            return added;
        }

        private AliasConversion CreateConversion(in KernelParameterShape shape, string host, int key)
        {
            var transfer = dialect.IsCuda ? shape.Cuda : shape.Cpu;
            var allocations = dialect.IsCuda
                ? (shape.MarshalsCudaArrays ? GSharpInternalNames.Launcher.DeviceArrays : "null")
                : GSharpInternalNames.Launcher.AliasHandles;
            return shape.IsArray
                ? new AliasConversion(key, host,
                    ConvertedArrayEmitter.GetElementShadowPath(shape, transfer),
                    transfer.ConvertedElementMarshalMethodName ?? Missing(shape),
                    transfer.ConvertedElementUnmarshalMethodName ?? Missing(shape),
                    allocations,
                    FindInStructUnmarshalArraysMethod(host))
                : new AliasConversion(key, host,
                    shape.AotStructPath ?? Missing(shape),
                    shape.MarshalMethodName ?? Missing(shape),
                    shape.UnmarshalMethodName ?? Missing(shape),
                    allocations,
                    FindInStructUnmarshalArraysMethod(host));
        }

        private string? FindInStructUnmarshalArraysMethod(string host)
        {
            foreach (var parameter in parameters)
            {
                if (parameter is
                    {
                        IsCustomStruct: true,
                        IsInReference: true,
                        UnmarshalArraysMethodName: { } methodName
                    } &&
                    parameter.TypeName == host)
                {
                    return methodName;
                }
            }

            return null;
        }

        private static string Missing(in KernelParameterShape shape) =>
            throw new InvalidOperationException($"Parameter '{shape.Identifier}' has no conversion of its elements.");
    }
}
