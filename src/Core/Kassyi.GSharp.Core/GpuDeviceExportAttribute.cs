namespace Kassyi.GSharp.Core;

/// <summary>
/// Records the transpiled device code of one <c>[GpuDeviceFunction]</c> or struct of the assembly, so that a kernel in
/// another assembly that calls it can place the same C++ in its own native module.
/// </summary>
/// <remarks>
/// <para>
/// The G# source generator writes one of these per device function and struct (<c>GSharpSharedDeviceExports.g.cs</c>);
/// user code never writes it. A consuming compilation reads the records from the referenced assembly's metadata, without
/// file I/O, and copies only the records that its kernels reach into its own <c>.g.cu</c> / <c>.g.cpp</c>, so the
/// native compiler sees one translation unit and inlines across the assembly boundary.
/// </para>
/// <para>
/// The record holds text only. <see cref="PreludeHash"/> and <see cref="FormatVersion"/> must match the consuming
/// compiler, which reports a mismatch instead of compiling text written for another prelude.
/// Set the MSBuild property <c>GSharpExportDeviceCode</c> to <c>false</c> to stop the generator from writing them.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
[ExcludeFromCodeCoverage]
// ReSharper disable UnusedMember.Global, UnusedAutoPropertyAccessor.Global -- Written by the generator, read from metadata
public sealed class GpuDeviceExportAttribute : Attribute
{
    /// <summary>Initializes a record.</summary>
    /// <param name="formatVersion">The version of the record layout.</param>
    /// <param name="preludeHash">
    /// The hash of what the text was written for: the CUDA and C++ preludes, the internal names and the record layout.
    /// </param>
    /// <param name="kind"><c>Function</c> or <c>Struct</c>.</param>
    /// <param name="id">The documentation comment ID of the function or struct.</param>
    public GpuDeviceExportAttribute(int formatVersion, string preludeHash, string kind, string id)
    {
        FormatVersion = formatVersion;
        PreludeHash = preludeHash;
        Kind = kind;
        Id = id;
    }

    /// <summary>Gets the version of the record layout.</summary>
    public int FormatVersion { get; }

    /// <summary>
    /// Gets the FNV-1a 64 hash of what the text was written for: the CUDA and C++ preludes and the internal names
    /// (<c>InternalNames.yml</c>, the spelling of the generated names), with the record layout.
    /// </summary>
    public string PreludeHash { get; }

    /// <summary>Gets the kind of the record: <c>Function</c> or <c>Struct</c>.</summary>
    public string Kind { get; }

    /// <summary>Gets the documentation comment ID of the function or struct.</summary>
    public string Id { get; }

    /// <summary>Gets or sets the C++ name (<c>__gsharp_fn_…</c> / <c>__gsharp_ty_…</c>), shortened when it is long.</summary>
    public string CppName { get; set; } = "";

    /// <summary>Gets or sets the C++ name before shortening, or an empty string when it was not shortened.</summary>
    public string CppFullName { get; set; } = "";

    /// <summary>Gets or sets the other C++ names the record defines: the constructors of a struct.</summary>
    public string[] DefinedNames { get; set; } = [];

    /// <summary>Gets or sets the documentation comment IDs of <see cref="DefinedNames"/>, in the same order.</summary>
    public string[] DefinedIds { get; set; } = [];

    /// <summary>
    /// Gets or sets the global C++ names (functions, types, constructors) that the CUDA text refers to and does not
    /// define itself.
    /// </summary>
    public string[] CudaReferences { get; set; } = [];

    /// <summary>Gets or sets the global C++ names that the C++ text refers to and does not define itself.</summary>
    public string[] CppReferences { get; set; } = [];

    /// <summary>
    /// Gets or sets the global C++ names that the native stack C++ text refers to and does not define itself.
    /// </summary>
    public string[] CppStackReferences { get; set; } = [];

    /// <summary>
    /// Gets or sets the names of <see cref="DefinedNames"/> before shortening, in the same order; an empty string for a
    /// name that was not shortened.
    /// </summary>
    public string[] DefinedFullNames { get; set; } = [];

    /// <summary>Gets or sets the frame type of a device function that suspends at a barrier on the CPU dialects.</summary>
    public string FrameName { get; set; } = "";

    /// <summary>Gets or sets the frame types that the frame contains by value.</summary>
    public string[] FrameDependencies { get; set; } = [];

    /// <summary>Gets or sets whether the device function reaches a phase barrier (it suspends on the CPU dialects).</summary>
    public bool Suspends { get; set; }

    /// <summary>Gets or sets whether the device function reaches a block barrier.</summary>
    public bool ReachesBlockBarrier { get; set; }

    /// <summary>
    /// Gets or sets whether a call of the device function depends on parallel execution: it reaches
    /// <c>Gpu.GridStrideLoop</c> or <c>Gpu.SyncGrid</c>, or the thread or block index, so it cannot run in a
    /// single-thread context (GSH0035).
    /// </summary>
    public bool IsParallelDependent { get; set; }

    /// <summary>Gets or sets whether the device function reaches a dynamic <c>SharedMemory&lt;T&gt;</c> declaration.</summary>
    public bool ReachesDynamicSharedMemory { get; set; }

    /// <summary>Gets or sets the site keys (16 hexadecimal digits) of the dynamic declarations that the function reaches.</summary>
    public string[] DynamicSharedMemorySites { get; set; } = [];

    /// <summary>Gets or sets what a call may write: <c>None</c>, <c>RefParameters</c> or <c>Memory</c>.</summary>
    public string Effect { get; set; } = "Memory";

    /// <summary>Gets or sets the CUDA forward declaration of a function.</summary>
    public string CudaSignature { get; set; } = "";

    /// <summary>Gets or sets the CUDA definition.</summary>
    public string CudaBody { get; set; } = "";

    /// <summary>Gets or sets the CUDA <c>Dispose</c> definition of a struct.</summary>
    public string CudaDispose { get; set; } = "";

    /// <summary>Gets or sets the C++ forward declaration of a function.</summary>
    public string CppSignature { get; set; } = "";

    /// <summary>Gets or sets the C++ definition.</summary>
    public string CppBody { get; set; } = "";

    /// <summary>Gets or sets the C++ <c>Dispose</c> definition of a struct.</summary>
    public string CppDispose { get; set; } = "";

    /// <summary>Gets or sets the native stack C++ forward declaration of a suspending device function.</summary>
    public string CppStackSignature { get; set; } = "";

    /// <summary>Gets or sets the native stack C++ definition of a suspending device function.</summary>
    public string CppStackBody { get; set; } = "";

    /// <summary>
    /// Gets or sets the native stack C++ <c>Dispose</c> text; always empty and kept so the dialect name table covers all
    /// six fields.
    /// </summary>
    public string CppStackDispose { get; set; } = "";

    /// <summary>Gets or sets the <c>#include</c> targets of the CUDA text.</summary>
    public string[] CudaIncludes { get; set; } = [];

    /// <summary>Gets or sets the <c>#include</c> targets of the C++ text.</summary>
    public string[] CppIncludes { get; set; } = [];

    /// <summary>Gets or sets the <c>#include</c> targets of the native stack C++ text.</summary>
    public string[] CppStackIncludes { get; set; } = [];

    /// <summary>Gets or sets whether the CUDA text could not be transpiled (it holds <c>#error</c> lines).</summary>
    public bool CudaFailed { get; set; }

    /// <summary>Gets or sets whether the C++ text could not be transpiled (it holds <c>#error</c> lines).</summary>
    public bool CppFailed { get; set; }

    /// <summary>Gets or sets whether the native stack C++ text could not be transpiled.</summary>
    public bool CppStackFailed { get; set; }

    /// <summary>
    /// Gets or sets the message of the exception that stopped the generator from writing the text of a failed record,
    /// or an empty string; a consumer that uses it states the message.
    /// </summary>
    public string InternalError { get; set; } = "";

    /// <summary>
    /// Gets or sets the error sites of the <c>throw</c> statements of the device function, one text per site (id, file,
    /// line, column, member, message, exception type, separated by U+001F); the assembly that places the function
    /// registers them, so a throw reports its place and its exception type.
    /// </summary>
    public string[] ErrorSites { get; set; } = [];

    /// <summary>
    /// Gets or sets whether the assembly holds the managed state machine of a suspending function (the frame struct,
    /// or a <c>private</c> frame struct with <c>__gsharp_enter_</c> and <c>__gsharp_number_frame_</c> entries when
    /// <see cref="PrivateManagedFrame"/> is set).
    /// </summary>
    public bool ManagedStateMachine { get; set; }

    /// <summary>
    /// Gets or sets whether the managed frame of a suspending function is <c>private</c> to its declaring type; a
    /// consumer then holds the frame as <c>object?</c> and runs the function through its <c>__gsharp_enter_</c> and
    /// <c>__gsharp_number_frame_</c> entries (#1991).
    /// </summary>
    public bool PrivateManagedFrame { get; set; }

    /// <summary>
    /// Gets or sets whether the assembly holds the managed version of a function that does not suspend and holds a
    /// managed-only rewrite (an operator macro, a float or double StackLinq Sum, Gpu.InlinePtx, or an int or long
    /// division that may divide the minimum by -1), directly or through a call, which the managed path of a consumer
    /// calls instead of the function.
    /// </summary>
    public bool ManagedVersion { get; set; }

    /// <summary>
    /// Gets or sets the parameters, one bit per ordinal (past the 32nd sharing the last bit), whose thread-variant
    /// argument makes only some threads reach a barrier of the device function, where uniform arguments do not (GSH0083
    /// at the call site).
    /// </summary>
    public int DivergentConditionParameters { get; set; }

    /// <summary>
    /// Gets or sets the parameters, one bit per ordinal, whose thread-variant argument makes some threads leave the
    /// device function early before a barrier, where uniform arguments do not.
    /// </summary>
    public int DivergentExitOnlyParameters { get; set; }

    /// <summary>
    /// Gets or sets whether some threads may leave the device function early before a barrier even with uniform
    /// arguments; a barrier of the caller after the call then diverges.
    /// </summary>
    public bool HasExitOnlyBarrier { get; set; }

    /// <summary>
    /// Gets or sets whether the device function reaches a barrier that waits for a fixed number of arrivals
    /// (<c>Gpu.SyncGrid</c>, an mbarrier); a captured launch of a kernel that calls it then needs an abort word.
    /// </summary>
    public bool ReachesArrivalBarrier { get; set; }

    /// <summary>
    /// Gets or sets whether the device function reaches a <c>SharedMemory&lt;T&gt;</c> declaration, static or
    /// dynamic; a kernel that calls it cannot run as C# one GPU thread at a time (<c>KernelExecution.CSharp</c>).
    /// </summary>
    public bool ReachesSharedMemory { get; set; }

    /// <summary>
    /// Gets or sets whether the device function reaches code whose C# meaning only the generated code gives (an
    /// operator macro, a float or double StackLinq Sum, Gpu.InlinePtx); a kernel that calls it cannot run as C#
    /// (<c>KernelExecution.CSharp</c>). Unlike <see cref="ManagedVersion"/>, it does not count an int or long division
    /// that may divide the minimum by -1, whose C# meaning the C# execution keeps; a record without it reads
    /// <see cref="ManagedVersion"/> in its place.
    /// </summary>
    public bool ReachesGeneratedMeaning { get; set; }

    /// <summary>
    /// Gets or sets whether the device function reaches a warp shuffle or warp match
    /// (<c>Warp.Shuffle*Sync</c>, <c>Gpu.Match*Sync</c>, <c>Warp.ActiveMask</c>), directly or through device functions
    /// it calls, as answered for the CPU stack models.
    /// </summary>
    public bool ReachesWarpShuffle { get; set; }

    /// <summary>
    /// Gets or sets whether the device function reaches <c>Warp.ActiveMask()</c>, directly or through device functions
    /// it calls, as answered for the CPU stack models.
    /// </summary>
    public bool ReachesActiveMask { get; set; }

    /// <summary>
    /// Gets or sets whether the device function reaches <c>Gpu.SyncGrid()</c>, directly or through device functions it
    /// calls, as answered for the CPU stack models.
    /// </summary>
    public bool ReachesGridBarrier { get; set; }

    /// <summary>
    /// Gets or sets whether the assembly holds the managed stack form (<c>__gsharp_stackmodel_</c>) of a suspending
    /// device function, which a consumer on the managed stack model calls instead of its state machine.
    /// </summary>
    public bool ManagedStackForm { get; set; }

    /// <summary>
    /// Gets or sets whether the suspending device function has a stack form only and no state-machine form; a consumer
    /// that does not run both CPU paths on the stack models reports GSH0089 at the call.
    /// </summary>
    public bool StackOnly { get; set; }

    /// <summary>
    /// Gets or sets whether a call of the device function may raise an exception that C# defines (a <c>throw</c>, an
    /// array element, a division by a divisor that may be zero, a checked operation, a call of a function that may
    /// throw ...). A record without it is taken as a function that may throw, so a consumer orders a call against the
    /// writes of the other operands of its expression.
    /// </summary>
    public bool MayThrow { get; set; } = true;
}
