using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Kassyi.GSharp.Core;

public static partial class ManagedGpuContext
{
    // The managed generated code reports every access to memory that other GPU threads can see to one of three entries,
    // before the access: a read, a write or an atomic operation. They hand the access to the race detector of the block
    // state (ManagedGpuContext.RaceDetection.cs), which throws GpuDataRaceException for a race. The generated code calls the generic functions below, which take the location by reference (so that the
    // location is evaluated once, in the C# order), report it and hand it back; they exist because the generated code
    // reports inside an expression, where it cannot declare a variable to hold the reference.

    private static readonly object s_raceSiteLock = new();
    private static readonly List<(int First, ManagedRaceSite[] Sites)> s_raceSiteTables = [];
    private static int s_raceSiteNext;

    // The sites that the detector does not check (ManagedRaceSiteCheck), by site number: 1 for such a site, 0 for one that
    // is checked or not registered. It is replaced by a copy, never changed in place, so that a reader takes no lock
    private static byte[] s_raceSiteChecks = [];

    /// <summary>
    /// Reports a read of <paramref name="size"/> bytes at <paramref name="address"/>. For generated code only.
    /// </summary>
    /// <param name="address">The address of the element or field read.</param>
    /// <param name="size">The size in bytes of what is read.</param>
    /// <param name="site">The site number of the access (<see cref="__gsharp_race_register_sites"/>).</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe void __gsharp_race_read(void* address, int size, int site)
    {
        if (GetActiveRace() is { } race && IsRaceSiteChecked(site))
        {
            race.Read(LinearThreadId, (nint)address, size, site);
        }
    }

    /// <summary>
    /// Reports a write of <paramref name="size"/> bytes at <paramref name="address"/>. For generated code only.
    /// </summary>
    /// <param name="address">The address of the element or field written.</param>
    /// <param name="size">The size in bytes of what is written.</param>
    /// <param name="site">The site number of the access (<see cref="__gsharp_race_register_sites"/>).</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe void __gsharp_race_write(void* address, int size, int site)
    {
        if (GetActiveRace() is { } race && IsRaceSiteChecked(site))
        {
            race.Write(LinearThreadId, (nint)address, size, site);
        }
    }

    /// <summary>
    /// Reports an atomic operation on <paramref name="size"/> bytes at <paramref name="address"/>. For generated code
    /// only.
    /// </summary>
    /// <param name="address">The address of the element or field the operation updates.</param>
    /// <param name="size">The size in bytes of the operand.</param>
    /// <param name="family">The <see cref="ManagedRaceAtomicFamily"/> of the operation, as an integer.</param>
    /// <param name="operand">
    /// The operand as a bit pattern of the size of the location, zero-extended: the value the operation adds (for a
    /// subtraction or a decrement the negated value: <c>-v</c> truncated to the size, so <c>1</c> for an increment and
    /// all ones for a decrement), the value it stores or combines, the limit of an increment or decrement with wrap; for
    /// a compare-and-swap the value it stores; 0 for an atomic read.
    /// </param>
    /// <param name="operand2">For a compare-and-swap the value it compares with, in the same form; 0 otherwise.</param>
    /// <param name="usesResult">Whether the code uses the value that the operation returns.</param>
    /// <param name="site">The site number of the access (<see cref="__gsharp_race_register_sites"/>).</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe void __gsharp_race_atomic(void* address, int size, int family, ulong operand, ulong operand2,
        bool usesResult, int site)
    {
        if (GetActiveRace() is { } race && IsRaceSiteChecked(site))
        {
            race.Atomic(LinearThreadId, (nint)address, size, (ManagedRaceAtomicFamily)family, operand, operand2,
                usesResult, site);
        }
    }

    /// <summary>
    /// Registers the table of the access sites of one generated method and returns the number of its first site: the
    /// site number of the access <c>k</c> of the table is the result plus <c>k</c>, and no two registered sites share a
    /// number. For generated code only.
    /// </summary>
    /// <param name="sites">The sites of the method, in source order.</param>
    /// <returns>The site number of the first entry of <paramref name="sites"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static int __gsharp_race_register_sites(ManagedRaceSite[] sites)
    {
        // A copy: the caller may change its array afterwards, and the table does not change with it
        var table = (ManagedRaceSite[])sites.Clone();
        lock (s_raceSiteLock)
        {
            var first = s_raceSiteNext;
            s_raceSiteNext = checked(first + table.Length);
            s_raceSiteTables.Add((first, table));
            RegisterUncheckedSites(first, table);
            return first;
        }
    }

    // The mark of the sites that are not checked, in a copy of the array that readers hold (called with the lock held)
    private static void RegisterUncheckedSites(int first, ManagedRaceSite[] table)
    {
        var marked = false;
        foreach (var site in table)
        {
            marked |= site.Check != ManagedRaceSiteCheck.Checked;
        }

        if (!marked)
        {
            return;
        }

        var checks = new byte[s_raceSiteNext];
        Array.Copy(s_raceSiteChecks, checks, s_raceSiteChecks.Length);
        for (var i = 0; i < table.Length; i++)
        {
            checks[first + i] = table[i].Check != ManagedRaceSiteCheck.Checked ? (byte)1 : (byte)0;
        }

        Volatile.Write(ref s_raceSiteChecks, checks);
    }

    /// <summary>
    /// Whether the race detector checks the access with the site number <paramref name="site"/>: not a site that is
    /// marked <see cref="ManagedRaceSiteCheck.AccessorReceiver"/>, <see cref="ManagedRaceSiteCheck.Volatile"/> or
    /// <see cref="ManagedRaceSiteCheck.WaitingValue"/>.
    /// </summary>
    internal static bool IsRaceSiteChecked(int site)
    {
        var checks = Volatile.Read(ref s_raceSiteChecks);
        return (uint)site >= (uint)checks.Length || checks[site] == 0;
    }

    /// <summary>
    /// Called by the generated code each time a block starts running, before any thread of it runs: once per block, and
    /// once per block in every grid phase of a launch that synchronizes the grid. The race detector starts a new epoch of
    /// the block there. For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __gsharp_race_begin_block()
    {
        ManagedRaceTally.Current?.RecordBlockStart();
        BeginRaceBlock(BlockIdxX, BlockIdxY, BlockIdxZ, BlockDimX, BlockDimY, LinearBlockId);
    }

    /// <summary>
    /// Called by the generated code when a block barrier has released the threads that waited at it, once for all of
    /// them; the race detector starts a new epoch of the block there. For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void __gsharp_race_barrier()
    {
        ManagedRaceTally.Current?.RecordBarrierRelease();
        GetActiveRace()?.Barrier();
    }

    /// <summary>
    /// Called by the stack runner each time a block starts running, in every grid phase
    /// (<see cref="__gsharp_race_begin_block"/>), on the thread of the scheduler, which has not taken the coordinates of
    /// the block.
    /// </summary>
    /// <param name="blockX">The x of the block in the grid.</param>
    /// <param name="blockY">The y of the block in the grid.</param>
    /// <param name="blockZ">The z of the block in the grid.</param>
    /// <param name="blockDimX">The number of threads of a block in x.</param>
    /// <param name="blockDimY">The number of threads of a block in y.</param>
    /// <param name="linearBlock">The index of the block in the grid, x fastest.</param>
    internal static void RaceBeginBlock(int blockX, int blockY, int blockZ, int blockDimX, int blockDimY,
        int linearBlock)
    {
        ManagedRaceTally.Current?.RecordBlockStart();
        BeginRaceBlock(blockX, blockY, blockZ, blockDimX, blockDimY, linearBlock);
    }

    /// <summary>
    /// Called by the stack runner when a block barrier has released the threads that waited at it
    /// (<see cref="__gsharp_race_barrier"/>).
    /// </summary>
    internal static void RaceBarrier() => __gsharp_race_barrier();

    /// <summary>The place of the access with the site number <paramref name="site"/>, when it is registered.</summary>
    internal static bool TryGetRaceSite(int site, out ManagedRaceSite place)
    {
        lock (s_raceSiteLock)
        {
            foreach (var (first, sites) in s_raceSiteTables)
            {
                if (site >= first && site - first < sites.Length)
                {
                    place = sites[site - first];
                    return true;
                }
            }
        }

        place = default;
        return false;
    }

    /// <summary>
    /// Reports a read of <paramref name="location"/> and returns its value: the form of a read of an element, a field
    /// or a reference. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="site">The site number of the read.</param>
    /// <returns>The value of the location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T __gsharp_race_load<T>(scoped in T location, int site)
        where T : allows ref struct
    {
        ReportRead(in location, site);
        return location;
    }

    /// <summary>
    /// Reports a read of <paramref name="location"/> and returns the location, which the caller reads through: the form
    /// of the reference that <c>Volatile.Read</c> takes. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="site">The site number of the read.</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref readonly T __gsharp_race_read_ref<T>(in T location, int site)
        where T : allows ref struct
    {
        ReportRead(in location, site);
        return ref location;
    }

    /// <summary>
    /// <c>location = value</c> that reports the write after the value is evaluated: the location is evaluated first, as
    /// C# does, then the value, which may wait for the other threads of the block (a barrier or a warp collective on the
    /// stack model), and the write is reported after it, in the epoch it happens in. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="value">The value to store.</param>
    /// <param name="site">The site number of the write.</param>
    /// <returns>The value stored.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T __gsharp_race_assign<T>(ref T location, T value, int site)
        where T : allows ref struct
    {
        ReportWrite(ref location, site);
        location = value;
        return value;
    }

    /// <summary>
    /// Reports a write to <paramref name="location"/> and returns the location, which the caller assigns to. For
    /// generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="site">The site number of the write.</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T __gsharp_race_write_ref<T>(ref T location, int site)
        where T : allows ref struct
    {
        ReportWrite(ref location, site);
        return ref location;
    }

    /// <summary>
    /// Reports a write to the <c>out</c> parameter <paramref name="location"/>, which may not be assigned yet, and
    /// returns the location, which the caller assigns to. The parameter keeps the value it has. For generated code
    /// only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The <c>out</c> parameter of the method that writes it.</param>
    /// <param name="site">The site number of the write.</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T __gsharp_race_write_out<T>([UnscopedRef] out T location, int site)
        where T : allows ref struct
    {
        Unsafe.SkipInit(out location);
        ReportWrite(ref location, site);
        return ref location;
    }

    /// <summary>
    /// Reports a read and a write of <paramref name="location"/> and returns the location: the form of a compound
    /// assignment, <c>++</c> and <c>--</c>. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="site">The site number of the access.</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref T __gsharp_race_update_ref<T>(ref T location, int site)
        where T : allows ref struct
    {
        ReportRead(in location, site);
        ReportWrite(ref location, site);
        return ref location;
    }

    /// <summary>
    /// Reports a read of the target of <c>??=</c>, keeps its address for the report of the write
    /// (<see cref="__gsharp_race_coalesce_value"/>), and returns the location. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="stage">The address of the location.</param>
    /// <param name="site">The site number of the access.</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe ref T __gsharp_race_coalesce_target<T>(ref T location, out nint stage, int site)
    {
        ReportRead(in location, site);
        stage = (nint)Unsafe.AsPointer(ref location);
        return ref location;
    }

    /// <summary>
    /// Reports the write of <c>??=</c> to the location that <paramref name="stage"/> holds, and returns the value. It
    /// runs only when the value is assigned, which is when the target holds null. For generated code only.
    /// </summary>
    /// <typeparam name="TLocation">The type of the location, whose size the write has.</typeparam>
    /// <typeparam name="TValue">The type of the value, as the right side of <c>??=</c> has it.</typeparam>
    /// <param name="stage">The address kept by <see cref="__gsharp_race_coalesce_target"/>.</param>
    /// <param name="value">The value, which the caller evaluated once.</param>
    /// <param name="site">The site number of the access.</param>
    /// <returns>The value.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe TValue __gsharp_race_coalesce_value<TLocation, TValue>(nint stage, TValue value, int site)
    {
        ReportWriteAt((void*)stage, Unsafe.SizeOf<TLocation>(), site);
        return value;
    }

    /// <summary>
    /// <c>array[index] = value</c> that reports the write after the value is evaluated, as C# checks the element: the
    /// array and the index first, then the value, then the null and bounds check. For generated code only.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="array">The array.</param>
    /// <param name="index">The index.</param>
    /// <param name="value">The value to store.</param>
    /// <param name="site">The site number of the write.</param>
    /// <returns>The value stored.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T __gsharp_race_store<T>(T[] array, int index, T value, int site)
    {
        ref var element = ref array[index];
        ReportWrite(ref element, site);
        element = value;
        return value;
    }

    /// <summary>
    /// <see cref="__gsharp_race_store{T}(T[], int, T, int)"/> for an index of a wider type (<see cref="uint"/> or
    /// <see cref="long"/>). For generated code only.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="array">The array.</param>
    /// <param name="index">The index.</param>
    /// <param name="value">The value to store.</param>
    /// <param name="site">The site number of the write.</param>
    /// <returns>The value stored.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T __gsharp_race_store<T>(T[] array, long index, T value, int site)
    {
        ref var element = ref array[index];
        ReportWrite(ref element, site);
        element = value;
        return value;
    }

    /// <summary>
    /// Reports an atomic operation that has no operand (an increment, a decrement, an atomic read) on
    /// <paramref name="location"/> and returns the location. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="family">The <see cref="ManagedRaceAtomicFamily"/> of the operation, as an integer.</param>
    /// <param name="operand">The operand: 1 for an increment or a decrement, 0 for an atomic read.</param>
    /// <param name="usesResult">Whether the code uses the value the operation returns.</param>
    /// <param name="site">The site number of the access.</param>
    /// <param name="negate">Whether the value added is the negation of <paramref name="operand"/> (a decrement).</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe ref T __gsharp_race_atomic_ref<T>(ref T location, int family, ulong operand, bool usesResult,
        int site, bool negate = false)
        where T : unmanaged
    {
        var bits = negate ? NegateBits(operand, sizeof(T)) : operand;
        ReportAtomic(Unsafe.AsPointer(ref location), sizeof(T), family, bits, 0, usesResult, site);
        return ref location;
    }

    /// <summary>
    /// <see cref="__gsharp_race_atomic_ref{T}"/> for a location passed with <c>in</c> (the <c>ref readonly</c> parameter
    /// of <c>Interlocked.Read</c>), which C# does not let overload it. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="family">The <see cref="ManagedRaceAtomicFamily"/> of the operation, as an integer.</param>
    /// <param name="operand">The operand: 0 for an atomic read.</param>
    /// <param name="usesResult">Whether the code uses the value the operation returns.</param>
    /// <param name="site">The site number of the access.</param>
    /// <param name="negate">Whether the value added is the negation of <paramref name="operand"/>.</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe ref readonly T __gsharp_race_atomic_read<T>(in T location, int family, ulong operand,
        bool usesResult, int site, bool negate = false)
        where T : unmanaged
    {
        var bits = negate ? NegateBits(operand, sizeof(T)) : operand;
        ReportAtomic(Unsafe.AsPointer(ref Unsafe.AsRef(in location)), sizeof(T), family, bits, 0, usesResult, site);
        return ref location;
    }

    /// <summary>
    /// Reports an atomic operation with one operand, for a call whose location argument is evaluated after its operand
    /// (named arguments in another order), and returns the location. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location and the operand.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="operand">The operand, kept by <see cref="__gsharp_race_atomic_first"/>.</param>
    /// <param name="family">The <see cref="ManagedRaceAtomicFamily"/> of the operation, as an integer.</param>
    /// <param name="usesResult">Whether the code uses the value the operation returns.</param>
    /// <param name="site">The site number of the access.</param>
    /// <param name="negate">Whether the value added is the negation of <paramref name="operand"/> (a subtraction).</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe ref T __gsharp_race_atomic_at<T>(ref T location, T operand, int family, bool usesResult,
        int site, bool negate = false)
        where T : unmanaged
    {
        var bits = OperandBits(operand);
        ReportAtomic(Unsafe.AsPointer(ref location), sizeof(T), family, negate ? NegateBits(bits, sizeof(T)) : bits, 0,
            usesResult, site);
        return ref location;
    }

    /// <summary>
    /// Reports a compare-and-swap for a call whose location argument is evaluated after both operands, and returns the
    /// location. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location and the operands.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="first">The operand evaluated first, kept by <see cref="__gsharp_race_atomic_first"/>.</param>
    /// <param name="second">The operand evaluated second, kept by <see cref="__gsharp_race_atomic_first"/>.</param>
    /// <param name="firstIsExpected">Whether the operand evaluated first is the one compared against the location.</param>
    /// <param name="usesResult">Whether the code uses the value the operation returns.</param>
    /// <param name="site">The site number of the access.</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe ref T __gsharp_race_atomic_at_compare<T>(ref T location, T first, T second,
        bool firstIsExpected, bool usesResult, int site)
        where T : unmanaged
    {
        var expected = OperandBits(firstIsExpected ? first : second);
        var stored = OperandBits(firstIsExpected ? second : first);
        ReportAtomic(Unsafe.AsPointer(ref location), sizeof(T), (int)ManagedRaceAtomicFamily.CompareExchange, stored,
            expected, usesResult, site);
        return ref location;
    }

    /// <summary>
    /// The index of an array element that C# converts from <see cref="ulong"/>: the conversion overflows at its place,
    /// before the right side of an assignment is evaluated. For generated code only.
    /// </summary>
    /// <param name="index">The index, which the caller evaluated in its own context.</param>
    /// <returns>The index as a <see cref="long"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long __gsharp_race_wide_index(ulong index) => checked((long)index);

    /// <summary>
    /// <see cref="__gsharp_race_wide_index(ulong)"/> for an index of type <see cref="nuint"/>. For generated code only.
    /// </summary>
    /// <param name="index">The index, which the caller evaluated in its own context.</param>
    /// <returns>The index as a <see cref="nint"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static nint __gsharp_race_wide_index(nuint index) => checked((nint)index);

    /// <summary>
    /// Keeps the address of the location of an atomic operation that has operands, which the call reports once its
    /// operands are evaluated (<see cref="__gsharp_race_atomic_value"/>,
    /// <see cref="__gsharp_race_atomic_compare"/>), and returns the location. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the location.</typeparam>
    /// <param name="location">The location, which the caller evaluated once.</param>
    /// <param name="stage">The address of the location.</param>
    /// <returns>The same location.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe ref T __gsharp_race_atomic_stage<T>(ref T location, out nint stage)
        where T : unmanaged
    {
        stage = (nint)Unsafe.AsPointer(ref location);
        return ref location;
    }

    /// <summary>
    /// Reports an atomic operation with one operand on the location that <paramref name="stage"/> holds, and returns
    /// the operand. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the operand.</typeparam>
    /// <param name="stage">The address kept by <see cref="__gsharp_race_atomic_stage"/>.</param>
    /// <param name="operand">The operand, which the caller evaluated once.</param>
    /// <param name="family">The <see cref="ManagedRaceAtomicFamily"/> of the operation, as an integer.</param>
    /// <param name="usesResult">Whether the code uses the value the operation returns.</param>
    /// <param name="site">The site number of the access.</param>
    /// <param name="negate">Whether the value added is the negation of <paramref name="operand"/> (a subtraction).</param>
    /// <returns>The operand.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe T __gsharp_race_atomic_value<T>(nint stage, T operand, int family, bool usesResult, int site,
        bool negate = false)
        where T : unmanaged
    {
        var bits = OperandBits(operand);
        ReportAtomic((void*)stage, sizeof(T), family, negate ? NegateBits(bits, sizeof(T)) : bits, 0, usesResult, site);
        return operand;
    }

    /// <summary>
    /// Keeps the first operand of a compare-and-swap, so that the call reports once it has evaluated the second one
    /// (<see cref="__gsharp_race_atomic_compare"/>), and returns it. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the operand.</typeparam>
    /// <param name="value">The operand, which the caller evaluated once.</param>
    /// <param name="first">The operand, for the second one's report.</param>
    /// <returns>The operand.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T __gsharp_race_atomic_first<T>(T value, out T first)
        where T : unmanaged
    {
        first = value;
        return value;
    }

    /// <summary>
    /// Reports a compare-and-swap on the location that <paramref name="stage"/> holds once both operands are
    /// evaluated, and returns the second one. For generated code only.
    /// </summary>
    /// <typeparam name="T">The type of the operands.</typeparam>
    /// <param name="stage">The address kept by <see cref="__gsharp_race_atomic_stage"/>.</param>
    /// <param name="first">The first operand of the call, kept by <see cref="__gsharp_race_atomic_first"/>.</param>
    /// <param name="second">The second operand of the call, which the caller evaluated once.</param>
    /// <param name="firstIsExpected">
    /// Whether the first operand is the one compared against the location (<c>Gpu.AtomicCAS</c>), not the one stored
    /// (<c>Interlocked.CompareExchange</c>).
    /// </param>
    /// <param name="usesResult">Whether the code uses the value the operation returns.</param>
    /// <param name="site">The site number of the access.</param>
    /// <returns>The second operand.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static unsafe T __gsharp_race_atomic_compare<T>(nint stage, T first, T second, bool firstIsExpected,
        bool usesResult, int site)
        where T : unmanaged
    {
        var expected = OperandBits(firstIsExpected ? first : second);
        var stored = OperandBits(firstIsExpected ? second : first);
        ReportAtomic((void*)stage, sizeof(T), (int)ManagedRaceAtomicFamily.CompareExchange, stored, expected,
            usesResult, site);
        return second;
    }

    // The two's complement of a bit pattern of size bytes (the value that a subtraction adds), zero-extended
    private static ulong NegateBits(ulong bits, int size) =>
        unchecked(0UL - bits) & (size >= sizeof(ulong) ? ulong.MaxValue : (1UL << (size * 8)) - 1);

    // The bit pattern of a value of at most 8 bytes, zero-extended (the managed path runs on little-endian hosts)
    private static ulong OperandBits<T>(T value)
        where T : unmanaged
    {
        // The bits are kept in eight bytes: a wider operand (a direct caller's struct) would write past them
        if (Unsafe.SizeOf<T>() > sizeof(ulong))
        {
            throw new ArgumentException(
                $"An atomic operand of {typeof(T)} has {Unsafe.SizeOf<T>()} bytes; the race entries take at most 8.",
                nameof(value));
        }

        ulong bits = 0;
        Unsafe.As<ulong, T>(ref bits) = value;
        return bits;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe void ReportRead<T>(scoped in T location, int site)
        where T : allows ref struct
    {
        var address = Unsafe.AsPointer(ref Unsafe.AsRef(in location));
        var size = Unsafe.SizeOf<T>();
        if (ManagedRaceTally.Current is { } tally)
        {
            tally.Record(new ManagedRaceReport(ManagedRaceAccessKind.Read, (nint)address, size, default, 0, 0, false, site));
        }

        __gsharp_race_read(address, size, site);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe void ReportWrite<T>(ref T location, int site)
        where T : allows ref struct =>
        ReportWriteAt(Unsafe.AsPointer(ref location), Unsafe.SizeOf<T>(), site);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe void ReportWriteAt(void* address, int size, int site)
    {
        if (ManagedRaceTally.Current is { } tally)
        {
            tally.Record(new ManagedRaceReport(ManagedRaceAccessKind.Write, (nint)address, size, default, 0, 0, false, site));
        }

        __gsharp_race_write(address, size, site);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe void ReportAtomic(void* address, int size, int family, ulong operand, ulong operand2,
        bool usesResult, int site)
    {
        if (ManagedRaceTally.Current is { } tally)
        {
            tally.Record(new ManagedRaceReport(ManagedRaceAccessKind.Atomic, (nint)address, size,
                (ManagedRaceAtomicFamily)family, operand, operand2, usesResult, site));
        }

        __gsharp_race_atomic(address, size, family, operand, operand2, usesResult, site);
    }
}
