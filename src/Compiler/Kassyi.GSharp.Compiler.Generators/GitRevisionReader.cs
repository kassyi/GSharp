#nullable enable
using System.Collections.Immutable;
using System.Diagnostics;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// Reads files and changed lines of git revisions of the repository in the current folder. File contents come through
/// one long-lived <c>git cat-file --batch</c> process, so that reading hundreds of files costs one process.
/// </summary>
internal sealed class GitRevisionReader : IDisposable
{
    private static readonly string[] s_repositoryLocationVariables =
    [
        "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_COMMON_DIR",
    ];

    private readonly string? _repository;
    private readonly Process _batch;
    private readonly Stream _batchOutput;

    /// <summary>Creates a reader of the repository in <paramref name="repository"/>, or of the current folder when it is <c>null</c>.</summary>
    public GitRevisionReader(string? repository = null)
    {
        _repository = repository;
        _batch = StartGit(["cat-file", "--batch"], redirectInput: true);
        _batchOutput = _batch.StandardOutput.BaseStream;
    }

    /// <summary>The text of <paramref name="path"/> at <paramref name="revision"/>, or <c>null</c> when the revision has no such file.</summary>
    public string? ReadFile(string revision, string path)
    {
        var request = Encoding.UTF8.GetBytes(revision + ":" + path + "\n");
        _batch.StandardInput.BaseStream.Write(request, 0, request.Length);
        _batch.StandardInput.BaseStream.Flush();
        var header = ReadLine();
        if (header.EndsWith(" missing", StringComparison.Ordinal))
        {
            return null;
        }

        // "<object id> <type> <size>"
        if (!int.TryParse(header.AsSpan(header.LastIndexOf(' ') + 1), out var size))
        {
            throw Failure("git cat-file returned an unexpected header for " + revision + ":" + path + ": " + header);
        }

        var buffer = new byte[size];
        var read = 0;
        while (read < size)
        {
            var count = _batchOutput.Read(buffer, read, size - read);
            if (count == 0)
            {
                throw Failure("git cat-file ended inside " + revision + ":" + path);
            }

            read += count;
        }

        _ = ReadLine(); // the newline that ends the object
        return Encoding.UTF8.GetString(buffer);
    }

    /// <summary>The paths of the <c>*.cs</c> files under <paramref name="folder"/> at <paramref name="revision"/>.</summary>
    public ImmutableArray<string> ListFiles(string revision, string folder)
    {
        var output = RunGit(["ls-tree", "-r", "--name-only", revision, "--", folder]);
        var paths = ImmutableArray.CreateBuilder<string>();
        foreach (var line in output.AsSpan().EnumerateLines())
        {
            if (line.EndsWith(".cs", StringComparison.Ordinal))
            {
                paths.Add(line.ToString());
            }
        }

        return paths.ToImmutable();
    }

    /// <summary>
    /// The lines the change from <paramref name="baseRevision"/> to <paramref name="headRevision"/> added, per file
    /// under <paramref name="folder"/>, for added and modified files. Renames are not followed (<c>--no-renames</c>): a
    /// renamed file is a new file, so a method added to it is still seen, and the old name is a deleted file.
    /// </summary>
    public ImmutableDictionary<string, ImmutableHashSet<int>> AddedLines(
        string baseRevision, string headRevision, string folder) =>
        UnifiedDiffLines.Parse(RunGit(
            ["-c", "core.quotepath=false", "diff", "-U0", "--no-color", "--no-renames", "--diff-filter=AM", baseRevision, headRevision, "--", folder]));

    public void Dispose()
    {
        _batch.StandardInput.Close();
        _batch.WaitForExit();
        _batch.Dispose();
    }

    private static GeneratorInputException Failure(string message) => new("git", 0, message);

    private string ReadLine()
    {
        var bytes = new List<byte>();
        while (true)
        {
            var next = _batchOutput.ReadByte();
            if (next < 0 || next == '\n')
            {
                return Encoding.UTF8.GetString([.. bytes]);
            }

            bytes.Add((byte)next);
        }
    }

    private string RunGit(string[] arguments)
    {
        using var process = StartGit(arguments, redirectInput: false);
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw Failure("git " + string.Join(' ', arguments) + " failed: " + error.GetAwaiter().GetResult());
        }

        return output;
    }

    private Process StartGit(string[] arguments, bool redirectInput)
    {
        var info = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectInput,
            StandardOutputEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
        };
        if (_repository is not null)
        {
            info.WorkingDirectory = _repository;

            // The repository is the folder asked for: variables inherited from a hook or an outer git command would send
            // git to another repository
            foreach (var variable in s_repositoryLocationVariables)
            {
                info.Environment.Remove(variable);
            }
        }

        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return Process.Start(info) ?? throw Failure("git could not be started.");
    }
}
