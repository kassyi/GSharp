namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// The <c>clones</c> mode: lists the groups of <see cref="CloneGroupFinder"/> for the compiler sources as YAML.
/// <c>clones [--root &lt;dir&gt;] [--out &lt;file&gt;]</c>; the root defaults to <c>src/Compiler/Kassyi.GSharp.Compiler</c>
/// of the checkout that contains the current directory, the output to standard output.
/// </summary>
public static class CloneReport
{
    private const string RootMarker = "Henicos.slnx";

    /// <summary>Runs the mode; <paramref name="args"/> excludes the mode name. Returns the exit code.</summary>
    public static int Run(string[] args, TextWriter error)
    {
        string? root = null;
        string? output = null;
        for (var i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || (args[i] != "--root" && args[i] != "--out"))
            {
                error.WriteLine("error : clones [--root <dir>] [--out <file>]");
                return Program.UsageExitCode;
            }

            if (args[i] == "--root")
            {
                root = args[i + 1];
            }
            else
            {
                output = args[i + 1];
            }
        }

        root ??= DefaultRoot();
        if (root is null || !Directory.Exists(root))
        {
            error.WriteLine("error : The folder to scan was not found; pass --root <dir>.");
            return Program.InputErrorExitCode;
        }

        var yaml = CloneGroupFinder.Format(CloneGroupFinder.Scan(root));
        if (output is null)
        {
            Console.Out.Write(yaml);
        }
        else
        {
            File.WriteAllText(output, yaml, new UTF8Encoding(false));
        }

        return 0;
    }

    private static string? DefaultRoot()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, RootMarker)))
            {
                return Path.Combine(dir.FullName, "src", "Compiler", "Kassyi.GSharp.Compiler");
            }
        }

        return null;
    }
}
