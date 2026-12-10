namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Writes the pins and the ranges that a managed launch hands to the race detector: the data of the array, span and
/// reference arguments of the kernel, and the array fields of its struct arguments, pinned (<c>fixed</c>) for the launch
/// so that the detector can key its records by address while the garbage collector cannot move them.
/// </summary>
/// <remarks>
/// A range is handed over only when the argument holds unmanaged elements and the launcher can pin it
/// (<see cref="KernelParameterShape.RaceRange"/>); any other data is not seen by the detector. The launch reads the ranges
/// from <c>ManagedStackRunner.Run</c> (the stack form) or <c>ManagedGpuContext.InitializeGrid</c> (the state machine).
/// </remarks>
internal static class ManagedRaceRangeEmitter
{
    private const string RangeType = "global::Kassyi.GSharp.Core.ManagedRaceRange";
    private const string RangesType = "global::System.ReadOnlySpan<" + RangeType + ">";

    /// <summary>The ranges of the arguments of the state machine launch of <paramref name="kernel"/>.</summary>
    public static ManagedRaceRanges ForStateMachine(in KernelHostModel kernel, in ArraySharingPlan sharing)
    {
        var builder = new RangeBuilder();
        foreach (var parameter in kernel.Parameters)
        {
            var name = Literal(parameter.Name);
            var element = parameter.ElementTypeName;
            switch (parameter.RaceRange)
            {
                case RaceRangeKind.Array when element is not null:
                    builder.AddArray(parameter.Identifier, element, name);
                    break;
                case RaceRangeKind.Span when element is not null:
                    builder.AddPinnedSpan(
                        parameter.PinnableReferenceExpression, parameter.Identifier + ".Length", element, name);
                    break;
                case RaceRangeKind.Reference when !sharing.TakesInReferenceGroupCopy(parameter.Ordinal):
                    builder.AddPinnedReference(parameter.Identifier, parameter.TypeName, name);
                    break;
            }

            AddFields(builder, parameter, parameter.Identifier);
        }

        return builder.ToRanges();
    }

    /// <summary>
    /// The ranges of the arguments of the stack launch of <paramref name="kernel"/>, whose spans and references the
    /// launch pins already (<see cref="CSharpExecutionPlan"/>), and whose arrays and array fields it has to pin.
    /// </summary>
    /// <param name="kernel">The kernel; its parameters are the arguments of <paramref name="plan"/>, in order.</param>
    /// <param name="plan">The plan of the launch.</param>
    /// <param name="sharing">
    /// The sharing plan of the arguments; an <c>in</c> reference that may take its group's copy has no range, as on the
    /// state machine.
    /// </param>
    public static ManagedRaceRanges ForStack(in KernelHostModel kernel, in CSharpExecutionPlan plan,
        in ArraySharingPlan sharing)
    {
        // The plan has one argument per parameter, in order (CSharpExecutionPlan.TryPlanArguments); the automatic result of
        // a kernel that returns a value is not an argument
        if (plan.Arguments.Length != kernel.Parameters.Length)
        {
            throw new InvalidOperationException(
                $"The plan of kernel '{kernel.MessageName}' has {plan.Arguments.Length} arguments for " +
                $"{kernel.Parameters.Length} parameters.");
        }

        var builder = new RangeBuilder();
        for (var i = 0; i < plan.Arguments.Length; i++)
        {
            var argument = plan.Arguments[i];
            var parameter = kernel.Parameters[i];
            var name = Literal(parameter.Name);
            var element = parameter.ElementTypeName;
            switch (parameter.RaceRange)
            {
                case RaceRangeKind.Array when argument.Kind == CSharpArgumentKind.Value && element is not null:
                    builder.AddArray(argument.Local, element, name);
                    break;
                // The array that the pinned variable of a ref array holds when the launch starts, as the state machine
                // registers it
                case RaceRangeKind.Array when argument is { Kind: CSharpArgumentKind.Ref, Pinned: { } pinned } &&
                                             element is not null:
                    builder.AddArray("(*" + pinned + ")", element, name);
                    break;
                case RaceRangeKind.Span when argument.Length is { } length && element is not null:
                    builder.AddRange(argument.Local, length, element, name);
                    break;
                case RaceRangeKind.Reference when argument.Kind is CSharpArgumentKind.Ref or CSharpArgumentKind.Out ||
                                                  (argument.Kind == CSharpArgumentKind.InReference &&
                                                   !sharing.TakesInReferenceGroupCopy(parameter.Ordinal)):
                    builder.AddRange(argument.Local, "1", argument.TypeName, name);
                    break;
            }

            if (argument.Kind == CSharpArgumentKind.Value)
            {
                AddFields(builder, parameter, argument.Local);
            }
        }

        return builder.ToRanges();
    }

    /// <summary>Writes the <c>fixed (...)</c> statements of <paramref name="ranges"/>, one per line.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="ranges">The ranges.</param>
    public static void WritePins(SourceWriter writer, in ManagedRaceRanges ranges)
    {
        if (ranges.Pins.IsDefault)
        {
            return;
        }

        foreach (var pin in ranges.Pins)
        {
            writer.AppendLine(pin);
        }
    }

    // global::System.ReadOnlySpan<global::Kassyi.GSharp.Core.ManagedRaceRange> __gsharp_race_ranges =
    // [
    //     new((global::System.IntPtr)<pointer>, (global::System.IntPtr)<count> * sizeof(<element>), sizeof(<element>), "<name>"), ...
    // ];
    /// <summary>Writes the local that holds the ranges (<see cref="GSharpInternalNames.RaceAccess.Ranges"/>).</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="ranges">The ranges, not empty.</param>
    public static void WriteRangesLocal(SourceWriter writer, in ManagedRaceRanges ranges)
    {
        writer.AppendLine($"{RangesType} {GSharpInternalNames.RaceAccess.Ranges} =");
        writer.AppendLine("[");
        for (var i = 0; i < ranges.Ranges.Length; i++)
        {
            writer.AppendLine(ranges.Ranges[i] + (i < ranges.Ranges.Length - 1 ? "," : string.Empty));
        }

        writer.AppendLine("];");
    }

    // The array fields of a struct argument passed by value, each a range named <argument>.<field>
    private static void AddFields(RangeBuilder builder, in KernelParameterShape parameter, string value)
    {
        foreach (var field in parameter.RaceFields)
        {
            builder.AddArray($"{value}.{field.Name}", field.ElementTypeName, Literal($"{parameter.Name}.{field.Name}"));
        }
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    // The pins and ranges in the order of the arguments; the pins are numbered in that order
    private sealed class RangeBuilder
    {
        private readonly ImmutableArray<string>.Builder _pins = ImmutableArray.CreateBuilder<string>();
        private readonly ImmutableArray<string>.Builder _ranges = ImmutableArray.CreateBuilder<string>();

        public ManagedRaceRanges ToRanges() => new(_pins.ToImmutable(), _ranges.ToImmutable());

        // fixed (<element>* <pin> = <array>): null for a null or an empty array, which the detector drops
        public void AddArray(string array, string element, string name)
        {
            var pin = NextPin();
            _pins.Add($"fixed ({element}* {pin} = {array})");
            AddRange(pin, $"({array}?.Length ?? 0)", element, name);
        }

        // fixed (<element>* <pin> = &<pinnable reference of the span>)
        public void AddPinnedSpan(string pinnableReference, string count, string element, string name)
        {
            var pin = NextPin();
            _pins.Add($"fixed ({element}* {pin} = &{pinnableReference})");
            AddRange(pin, count, element, name);
        }

        // fixed (<type>* <pin> = &<variable>): one element
        public void AddPinnedReference(string variable, string type, string name)
        {
            var pin = NextPin();
            _pins.Add($"fixed ({type}* {pin} = &{variable})");
            AddRange(pin, "1", type, name);
        }

        public void AddRange(string pointer, string count, string element, string name) =>
            _ranges.Add($"new((global::System.IntPtr){pointer}, (global::System.IntPtr){count} * sizeof({element}), sizeof({element}), {name})");

        private string NextPin() => GSharpInternalNames.RaceAccess.PinPrefix + _pins.Count.ToString(CultureInfo.InvariantCulture);
    }
}
