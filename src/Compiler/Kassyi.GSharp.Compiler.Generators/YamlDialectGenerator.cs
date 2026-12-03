namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>Generates C# dialect classes implementing ITranspilerDialect from YAML configuration files.</summary>
public static class YamlDialectGenerator
{
    /// <summary>
    /// Discovers YAML dialect files in <paramref name="inputDir"/> and generates dialect C# classes in
    /// <paramref name="outputDir"/>. A <c>*Dialect.g.cs</c> file in <paramref name="outputDir"/> that no dialect wrote
    /// this time is deleted, so a dialect removed from the input is not compiled from an earlier build.
    /// </summary>
    /// <exception cref="GeneratorInputException">A dialect file cannot be read as a dialect.</exception>
    public static void Run(string inputDir, string outputDir)
    {
        if (!Directory.Exists(inputDir))
        {
            throw new GeneratorInputException(inputDir, 0, "The dialect YAML directory does not exist.");
        }

        var dialectDefinitions = ReadDefinitions(inputDir);
        var defMap = new Dictionary<string, DialectDefinition>(StringComparer.Ordinal);
        foreach (var def in dialectDefinitions)
        {
            defMap.Add(def.Name, def);
        }

        foreach (var def in dialectDefinitions)
        {
            CheckInheritance(def, defMap);
        }

        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in dialectDefinitions)
        {
            sources.Add($"{def.Name}Dialect.g.cs", GenerateDialectClass(def, defMap));
        }

        WriteSources(outputDir, sources);
    }

    // The dialect files under inputDir in ordinal path order; a name defined twice (also in another case) is an error.
    private static List<DialectDefinition> ReadDefinitions(string inputDir)
    {
        var paths = Directory.GetFiles(inputDir, "*.*", SearchOption.AllDirectories);
        Array.Sort(paths, StringComparer.Ordinal);

        var dialectDefinitions = new List<DialectDefinition>();
        // Names that differ only in case would write the same file on a case-insensitive file system.
        var byFileName = new Dictionary<string, DialectDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (!path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var def = DialectDefinition.Parse(File.ReadAllText(path), path);
            if (byFileName.TryGetValue(def.Name, out var other))
            {
                throw new GeneratorInputException(path, def.Line,
                    $"The dialect '{def.Name}' is also defined in {other.Path} ('{other.Name}').");
            }

            dialectDefinitions.Add(def);
            byFileName.Add(def.Name, def);
        }

        return dialectDefinitions;
    }

    // Writes every source and deletes the *Dialect.g.cs files that no dialect wrote this time.
    private static void WriteSources(string outputDir, Dictionary<string, string> sources)
    {
        Directory.CreateDirectory(outputDir);
        foreach (var stale in Directory.GetFiles(outputDir, "*Dialect.g.cs"))
        {
            if (!sources.ContainsKey(Path.GetFileName(stale)))
            {
                File.Delete(stale);
            }
        }

        foreach (var source in sources)
        {
            File.WriteAllText(Path.Combine(outputDir, source.Key), source.Value, Encoding.UTF8);
        }
    }

    // A base dialect must be one of the inputs (the generated class derives from <base>Dialect),
    // and the chain must end.
    private static void CheckInheritance(DialectDefinition def, Dictionary<string, DialectDefinition> definitions)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { def.Name };
        for (var current = def; current.Inherits is { } baseName;)
        {
            if (!definitions.TryGetValue(baseName, out var parent))
            {
                throw new GeneratorInputException(current.Path, current.Line,
                    $"The dialect '{current.Name}' inherits '{baseName}', which no dialect YAML file defines.");
            }

            if (!visited.Add(parent.Name))
            {
                throw new GeneratorInputException(def.Path, def.Line,
                    $"The dialect '{def.Name}' inherits from itself through '{baseName}'.");
            }

            current = parent;
        }

        var backend = GetInheritedValue(def, definitions, static d => d.Backend);
        if (backend is not ("Cuda" or "Cpp"))
        {
            throw new GeneratorInputException(def.Path, def.Line,
                $"The dialect '{def.Name}' must set Backend to Cuda or Cpp, " +
                $"itself or through Inherits (got '{backend}').");
        }

        if (GetInheritedValue(def, definitions, static d => d.Capabilities) is { } capabilities)
        {
            foreach (var flag in capabilities.Split([',', '|']))
            {
                var name = flag.AsSpan().Trim().ToString();
                if (name.Length > 0 && !SyntaxFacts.IsValidIdentifier(name))
                {
                    throw new GeneratorInputException(def.Path, def.Line,
                        $"The capability '{name}' of the dialect '{def.Name}' " +
                        "is not a valid DialectCapabilities name.");
                }
            }
        }
    }

    private static string GenerateDialectClass(DialectDefinition def, Dictionary<string, DialectDefinition> definitions)
    {
        using var writer = new SourceWriter();

        writer.AppendGeneratedFileHeader();
        writer.Line("using System;");
        writer.Line("using System.Collections.Generic;");
        writer.Line("using Kassyi.GSharp.Compiler.Layout;");
        writer.Line("using Kassyi.GSharp.Compiler.Dialects;");
        writer.Line();
        writer.Line("namespace Kassyi.GSharp.Compiler.Dialects;");
        writer.Line();

        var baseClass = string.IsNullOrEmpty(def.Inherits) ? "YamlDialectBase" : $"{def.Inherits}Dialect";

        writer.Line($"public class {def.Name}Dialect : {baseClass}");
        using (writer.Scope())
        {
            writer.Line($"public override string Name => {CSharpStringLiteral.Quote(def.Name + "Dialect")};");
            EmitBackendAndCapabilities(writer, def, definitions);
            EmitLayoutProperties(writer, def);
            EmitTypeMappings(writer, def);
            EmitIntrinsicMappings(writer, def);
        }

        return writer.ToString();
    }

    private static void EmitBackendAndCapabilities(
        SourceWriter writer,
        DialectDefinition def,
        Dictionary<string, DialectDefinition> definitions)
    {
        var backend = GetInheritedValue(def, definitions, static d => d.Backend);
        // CheckInheritance has rejected any other value.
        var isCuda = backend == "Cuda";
        writer.Line($"public override bool IsCuda => {(isCuda ? "true" : "false")};");

        // Capabilities
        var capabilities = GetInheritedValue(def, definitions, static d => d.Capabilities);
        if (capabilities != null)
        {
            writer.Line(
                $"public override Kassyi.GSharp.Compiler.Dialects.DialectCapabilities Capabilities => " +
                $"{FormatCapabilityFlags(capabilities)};");
        }
    }

    private static void EmitLayoutProperties(SourceWriter writer, DialectDefinition def)
    {
        // Layout (ArrayView / Pointer)
        if (def.Layout.TryGetValue("ArrayView", out var arrayViewLayout))
        {
            var size = arrayViewLayout.Size;
            var align = arrayViewLayout.Align;
            writer.Line($"public override TypeLayout ArrayViewLayout => new TypeLayout({size}, {align});");
        }

        if (def.Layout.TryGetValue("Pointer", out var pointerLayout))
        {
            var size = pointerLayout.Size;
            var align = pointerLayout.Align;
            writer.Line($"public override TypeLayout PointerLayout => new TypeLayout({size}, {align});");
        }
    }

    private static void EmitTypeMappings(SourceWriter writer, DialectDefinition def)
    {
        if (def.Types.Count == 0)
        {
            return;
        }

        EmitTryMapType(writer, def);
        EmitTryGetMappedTypeLayout(writer, def);
    }

    private static void EmitTryMapType(SourceWriter writer, DialectDefinition def)
    {
        writer.Line("public override bool TryMapType(string fullyQualifiedName, out string mappedType)");
        using (writer.Scope())
        {
            writer.Line("switch (fullyQualifiedName)");
            using (writer.Scope())
            {
                foreach (var kvp in def.Types)
                {
                    var key = CSharpStringLiteral.Quote(kvp.Key);
                    var val = CSharpStringLiteral.Quote(kvp.Value.CppType);
                    writer.Line($"case {key}: mappedType = {val}; return true;");
                }
            }

            writer.Line("return base.TryMapType(fullyQualifiedName, out mappedType);");
        }
    }

    private static void EmitTryGetMappedTypeLayout(SourceWriter writer, DialectDefinition def)
    {
        var hasAnyLayout = false;
        foreach (var kvp in def.Types)
        {
            if (kvp.Value.HasLayout)
            {
                hasAnyLayout = true;
                break;
            }
        }

        if (!hasAnyLayout)
        {
            return;
        }

        writer.Line("public override bool TryGetMappedTypeLayout(string fullyQualifiedName, out TypeLayout layout)");
        using (writer.Scope())
        {
            writer.Line("switch (fullyQualifiedName)");
            using (writer.Scope())
            {
                foreach (var kvp in def.Types)
                {
                    if (kvp.Value.Size is { } size && kvp.Value.Align is { } align)
                    {
                        var key = CSharpStringLiteral.Quote(kvp.Key);
                        var packFloor = kvp.Value.ForcedAlign ? align : 1;
                        writer.Line(
                            $"case {key}: layout = new TypeLayout({size}, {align}, {packFloor}); return true;");
                    }
                }
            }

            writer.Line("return base.TryGetMappedTypeLayout(fullyQualifiedName, out layout);");
        }
    }

    private static void EmitIntrinsicMappings(SourceWriter writer, DialectDefinition def)
    {
        if (def.Intrinsics.Count == 0)
        {
            return;
        }

        writer.Line(
            "protected override bool TryMapIntrinsicCore(string signature, out string mappedExpression)");
        using (writer.Scope())
        {
            writer.Line("switch (signature)");
            using (writer.Scope())
            {
                foreach (var kvp in def.Intrinsics)
                {
                    var key = CSharpStringLiteral.Quote(kvp.Key);
                    var val = CSharpStringLiteral.Quote(kvp.Value);
                    writer.Line($"case {key}: mappedExpression = {val}; return true;");
                }
            }

            writer.Line("return base.TryMapIntrinsicCore(signature, out mappedExpression);");
        }
    }

    // Converts YAML flags such as "HardwareAtomics, SharedMemory" (',' or '|' separated) into a C# flags OR expression.
    private static string FormatCapabilityFlags(string capabilities)
    {
        const string EnumType = "Kassyi.GSharp.Compiler.Dialects.DialectCapabilities";
        using var expression = new SourceWriter();
        var start = 0;
        for (var i = 0; i <= capabilities.Length; i++)
        {
            if (i < capabilities.Length && capabilities[i] != ',' && capabilities[i] != '|')
            {
                continue;
            }

            var name = capabilities.AsSpan(start, i - start).Trim();
            start = i + 1;
            if (name.IsEmpty)
            {
                continue;
            }

            expression.AppendIf(expression.Length > 0, " | ");
            expression.Append($"{EnumType}.{name.ToString()}");
        }

        return expression.Length > 0 ? expression.ToString() : EnumType + ".None";
    }

    private static string? GetInheritedValue(DialectDefinition def, Dictionary<string, DialectDefinition> definitions,
        Func<DialectDefinition, string?> selector)
    {
        var val = selector(def);
        if (!string.IsNullOrEmpty(val))
        {
            return val;
        }

        if (!string.IsNullOrEmpty(def.Inherits) && definitions.TryGetValue(def.Inherits ?? "", out var parent))
        {
            return GetInheritedValue(parent, definitions, selector);
        }

        return null;
    }
}
