using System.Globalization;
using BenchmarkDotNet.Running;
using Henicos.Benchmarks.Comparison;
using Henicos.Benchmarks.ComputeBenchmarks;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

namespace Henicos.Benchmarks;

/// <summary>
/// Console application entry point and command-line dispatcher for the Henicos Pi benchmark suite.
/// </summary>
internal class Program
{
    private const string UsageText = """
        Henicos.Benchmarks - High-Performance GPU & CPU Number Theory Suite

        Usage: dotnet run -c Release -- <command> [options]

        Commands:
          gpu-pi [digits] [options]  GPU Chudnovsky Pi computation (default: 10,000)
                                     Options:
                                       --out <path>        Write result digits to file
                                       --threshold <terms> CPU/GPU hybrid threshold (default: 8192)
                                       --hex               Output [digits] hexadecimal digits instead
          cpu-pi [digits]            CPU Chudnovsky Pi baseline computation (default: 10,000)
          tf [exponent] [maxP]       Mersenne trial factoring benchmark (default: 71428571, 4000000000)
          prp [exponent] [base]      Fermat PRP test with verified checkpoints (default: 71428571, 3)
                                     Options:
                                       --proof <path>      Emit a binary Pietrzak PRP proof to <path>
                                       --proof-power <k>   Halving tree depth k (default: 8)
                                       --bench [steps]     Measure steady-state throughput (default: 512 steps)
          prp-verify <proof-path>    Verify a binary Pietrzak PRP proof file
          bbp [offset] [count]       Extract hexadecimal Pi digits via BBP (default: offset 0, count 16)
          compute-bench [suite]      Run compute performance benchmark (sgemm, sha256, bs, reduce, mandelbrot,
                                     empty, fma, branch, memcopy, transpose, micro, all) (default: all)
                                     Options:
                                       --json              Output benchmark results in JSON format
          gpu-metrics [name]         Run a kernel benchmark under BenchmarkDotNet with GPU event timing
                                     (mandelbrot, empty, fma, branch, memcopy, transpose)
          arithmetic [words] [iters] Run GpuBigFloat arithmetic benchmark (default: 2048 words, 1000 iters)
          arithmetic wide            Divide / Rsqrt with operands much wider than the result, cut on and off
          arithmetic sqrt-path       GpuBigInt.Sqrt mega-kernel vs precision doubling at NTT boundaries
          arithmetic modpow          GpuBigInt.ModPow zero-sync loop above 1024 bits (ModulusBits x ExponentBits)
          arithmetic ntt-product     Mega-kernel and standalone NTT products (2^10..2^24)
                                     (about 9 minutes; run only when named, not part of the default run)
          gbi-linq [elements] [words] Run GpuBigInt + StackLinq + CUDA Graph benchmark
                                     Options:
                                       --benchmark         Run via BenchmarkDotNet instead of instant runner
          generator-bench [bdn-args] Run in-process Roslyn Source Generator & Analyzer benchmark (no GPU)
                                     (also accepts BenchmarkDotNet flags directly, e.g. --filter *GeneratorBenchmark*)
          bench-compare <base> <head> [options]
                                     Compare the *-report-full.json reports of two runs per benchmark with a
                                     Mann-Whitney U test; exit 1 on a significant slowdown (bench-compare --help)
          help, -h, --help           Display this help message

        Digits supports SI prefixes like 100k, 1M, 100M (e.g. `gpu-pi 100M`).
        """;

    /// <summary>The arithmetic target that runs only when named: its matrix takes about 9 minutes.</summary>
    private const string NamedOnlyArithmeticTarget = "ntt-product";

    private static readonly (string Target, Type BenchmarkType)[] s_arithmeticBenchmarks =
    [
        ("gbf", typeof(GpuBigFloatBenchmark)),
        ("gbi", typeof(GpuBigIntBenchmark)),
        ("wide", typeof(GpuBigFloatWideOperandBenchmark)),
        ("sqrt-path", typeof(GpuBigIntSqrtPathBenchmark)),
        ("modpow", typeof(GpuBigIntModPowBenchmark)),
        (NamedOnlyArithmeticTarget, typeof(GpuBigIntNttProductBenchmark))
    ];

    private static int Main(string[] args)
    {
        try
        {
            return Execute(args);
        }
        catch (Exception ex)
        {
            Logger<Program>.Error(ex, "An unhandled exception occurred");
            return 1;
        }
    }

    private static int Execute(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 0;
        }

#pragma warning disable RS0030 // CLI argument normalization
        var command = args[0].ToLowerInvariant();
#pragma warning restore RS0030

        return command switch
        {
            "-h" or "--help" or "help" => PrintUsage(),
            "gpu-pi" => RunGpuPi(args[1..]),
            "cpu-pi" => RunCpuPi(args[1..]),
            "tf" => RunTrialFactoring(args[1..]),
            "prp" => RunFermatPrp(args[1..]),
            "prp-verify" => RunFermatPrpVerify(args[1..]),
            "bbp" => RunBbp(args[1..]),
            "compute-bench" => RunComputeBench(args[1..]),
            "gpu-metrics" => RunGpuMetricsBench(args[1..]),
            "arithmetic" => RunArithmeticBench(args[1..]),
            "stacklinq" => RunStackLinqBench(args[1..]),
            "stacklinq-gpu" => RunStackLinqGpuBench(args[1..]),
            "gbi-linq" => RunGpuBigIntLinqBench(args[1..]),
            "generator-bench" => RunGeneratorBench(args[1..]),
            "bench-compare" => BenchCompareCommand.Run(args[1..], Console.Out, Console.Error),
            _ when args[0].StartsWith('-') => RunBenchmarkSwitcher(args),
            _ when LooksLikeDigits(args[0]) => RunCpuPi(args),
            _ => HandleUnknownCommand(command)
        };
    }

    private static int PrintUsage()
    {
        Logger<Program>.Info(UsageText);
        return 0;
    }

    private static int HandleUnknownCommand(string command)
    {
        Logger<Program>.Warning($"Unknown command: '{command}'\n");
        PrintUsage();
        return 1;
    }

    private static int RunComputeBench(string[] args)
    {
        var suite = "all";
        var json = false;

        foreach (var arg in args)
        {
            if (arg.Equals("--json", StringComparison.OrdinalIgnoreCase))
            {
                json = true;
            }
            else
            {
#pragma warning disable RS0030 // CLI argument normalization
                suite = arg.ToLowerInvariant();
#pragma warning restore RS0030
            }
        }

        var logOut = json ? Console.Error : Console.Out;
        var results = ComputeBenchmarkRunner.RunSuite(suite, iterations: 10, logOut);

        if (results.Count == 0)
        {
            return 1;
        }

        if (json)
        {
            ComputeBenchmarkReporter.ReportJson(results, Console.Out);
        }
        else
        {
            ComputeBenchmarkReporter.ReportTable(results, logOut);
        }

        var allSuccess = true;
        foreach (var r in results)
        {
            if (r.Success)
            {
                continue;
            }

            allSuccess = false;
            break;
        }

        return allSuccess ? 0 : 1;
    }

    private static int RunGpuMetricsBench(string[] args)
    {
#pragma warning disable RS0030 // CLI argument normalization
        var target = args.Length > 0 ? args[0].ToLowerInvariant() : "";
#pragma warning restore RS0030

        Type? adapter = target switch
        {
            "mandelbrot" => typeof(MandelbrotAdapter),
            "empty" => typeof(EmptyKernelAdapter),
            "fma" => typeof(MathFmaAdapter),
            "branch" => typeof(BranchDivergenceAdapter),
            "memcopy" => typeof(MemoryCopyAdapter),
            "transpose" => typeof(TransposeAdapter),
            _ => null
        };

        if (adapter is null)
        {
            Logger<Program>.Warning("Usage: gpu-metrics <mandelbrot|empty|fma|branch|memcopy|transpose>");
            return 1;
        }

        BenchmarkRunner.Run(adapter, args: args[1..]);
        return 0;
    }

    /// <summary>Whether <c>arithmetic &lt;target&gt;</c> runs the benchmark <paramref name="name"/>; <c>all</c> leaves out the named-only one.</summary>
    internal static bool ShouldRunArithmeticTarget(string target, string name) =>
        target == name || (target == "all" && name != NamedOnlyArithmeticTarget);

    private static int RunArithmeticBench(string[] args)
    {
        var hasTarget = args.Length > 0 && !args[0].StartsWith('-');
#pragma warning disable RS0030 // CLI argument normalization
        var target = hasTarget ? args[0].ToLowerInvariant() : "all";
#pragma warning restore RS0030
        var bdnArgs = hasTarget ? args[1..] : args;

        foreach (var (name, benchmarkType) in s_arithmeticBenchmarks)
        {
            if (ShouldRunArithmeticTarget(target, name))
            {
                Logger<Program>.Info($"Running {benchmarkType.Name}...");
                BenchmarkRunner.Run(benchmarkType, args: bdnArgs);
            }
        }

        return 0;
    }

    private static int RunStackLinqBench(string[] args)
    {
        Logger<Program>.Info("Running StackLinq vs System.Linq Benchmark...");
        BenchmarkRunner.Run<StackLinqBenchmark>(args: args);
        return 0;
    }

    private static int RunStackLinqGpuBench(string[] args)
    {
        Logger<Program>.Info("Running StackLinq GPU Benchmark...");
        BenchmarkRunner.Run<StackLinqGpuBenchmark>(args: args);
        return 0;
    }

    private static int RunGeneratorBench(string[] args)
    {
        Logger<Program>.Info("Running GeneratorBenchmark (Roslyn Source Generator & Analyzers in-process)...");
        BenchmarkRunner.Run<GeneratorBenchmark>(args: args);
        return 0;
    }

    private static int RunBenchmarkSwitcher(string[] args)
    {
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
        return 0;
    }

    private static int RunGpuBigIntLinqBench(string[] args)
    {
        var elements = 256;
        var words = 8;
        var isBenchmarkDotNet = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Equals("--benchmark", StringComparison.OrdinalIgnoreCase))
            {
                isBenchmarkDotNet = true;
            }
            else if (int.TryParse(arg, out var val))
            {
                if (i == 0)
                {
                    elements = val;
                }
                else if (i == 1)
                {
                    words = val;
                }
            }
        }

        if (isBenchmarkDotNet)
        {
            Logger<Program>.Info("Running BenchmarkDotNet suite for GpuBigIntLinqBenchmark...");
            BenchmarkRunner.Run<GpuBigIntLinqBenchmark>();
        }
        else
        {
            GpuBigIntLinqBenchmark.RunDirectBenchmark(elements, words);
        }

        return 0;
    }

    private static int RunGpuPi(string[] args)
    {
        if (!TryParseGpuPiArgs(args, out var targetDigits, out var outPath, out var thresholdTerms, out var asHex))
        {
            return 1;
        }

        using TextWriter writer = outPath != null
            ? new StreamWriter(outPath, append: false)
            : new HeadTailTrackerWriter();

        ChudnovskyAlgorithm.ComputePi(targetDigits, writer, thresholdTerms, asHex);
        LogGpuPiResult(writer, outPath, asHex);
        return 0;
    }

    internal static bool TryParseGpuPiArgs(
        string[] args,
        out int targetDigits,
        out string? outPath,
        out int thresholdTerms,
        out bool asHex)
    {
        targetDigits = 10000;
        outPath = null;
        thresholdTerms = 8192;
        asHex = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
#pragma warning disable RS0030 // CLI argument normalization
            switch (arg.ToLowerInvariant())
#pragma warning restore RS0030
            {
                case "--out" when i + 1 < args.Length:
                    outPath = args[++i];
                    break;
                case "--threshold" when i + 1 < args.Length:
                    if (!TryParseThreshold(args[++i], out thresholdTerms))
                    {
                        return false;
                    }

                    break;
                case "--hex":
                    asHex = true;
                    break;
                default:
                    if (!arg.StartsWith('-') && i == 0)
                    {
                        targetDigits = ParseDigits(arg);
                    }

                    break;
            }
        }

        return true;
    }

    private static bool TryParseThreshold(string arg, out int threshold)
    {
        if (int.TryParse(arg, out var thresh) && thresh > 0)
        {
            threshold = thresh;
            return true;
        }

        Logger<Program>.Error("Error: --threshold must be a positive integer greater than zero.");
        threshold = 0;
        return false;
    }

    private static void LogGpuPiResult(TextWriter writer, string? outPath, bool asHex)
    {
        if (outPath == null && writer is HeadTailTrackerWriter ht)
        {
            if (asHex)
            {
                Logger<Program>.Info($"Result (Hex): {ht.GetPreview()}");
                Logger<Program>.Info($"Hex output tracked. Length: {ht.TotalCharactersWritten} chars.");
            }
            else
            {
                Logger<Program>.Info($"Result: {ht.GetPreview()}");
            }
        }
        else if (outPath != null)
        {
            Logger<Program>.Info(asHex ? "Hex output dumped to file." : "Decimal output dumped to file.");
        }
    }

    private static int RunCpuPi(string[] args)
    {
        Logger<Program>.Info("Henicos.Benchmarks - Chudnovsky Binary Splitting (CPU Baseline)");

        var digits = args.Length > 0 ? ParseDigits(args[0]) : 10000;

        Logger<Program>.Info($"Calculating {digits:N0} digits of Pi...");

        var sw = Stopwatch.StartNew();
        var pi = ChudnovskyAlgorithm.ComputePi(digits);
        sw.Stop();

        Logger<Program>.Info(pi.Length > 100
            ? $"Result: {pi[..50]}...{pi[^50..]}"
            : $"Result: {pi}");
        Logger<Program>.Info($"Total Time: {sw.ElapsedMilliseconds} ms");

        return 0;
    }

    private static int RunTrialFactoring(string[] args)
    {
        var exponent = 71428571;
        var maxP = 4000000000u;

        if (args.Length > 0 && int.TryParse(args[0], out var e))
        {
            exponent = e;
        }

        if (args.Length > 1 && uint.TryParse(args[1], out var mp))
        {
            maxP = mp;
        }

        TrialFactoringBenchmark.RunTrialFactoring(exponent, maxP);
        return 0;
    }

    private static int RunFermatPrp(string[] args)
    {
        var exponent = 71428571;
        var @base = 3u;
        string? proofPath = null;
        var proofPower = 0;

        if (args.Length > 0 && !args[0].StartsWith('-') && int.TryParse(args[0], out var e))
        {
            exponent = e;
        }

        if (args.Length > 1 && !args[1].StartsWith('-') && uint.TryParse(args[1], out var a))
        {
            @base = a;
        }

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--bench", StringComparison.OrdinalIgnoreCase))
            {
                var benchIterations = 512;
                if (i + 1 < args.Length && int.TryParse(args[i + 1], out var parsedIters) && parsedIters > 0)
                {
                    benchIterations = parsedIters;
                }

                FermatPrpBenchmark.RunThroughputBenchmark(exponent, @base, benchIterations);
                return 0;
            }

            if (args[i].Equals("--proof", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                proofPath = args[++i];
            }
            else if (args[i].Equals("--proof-power", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (!int.TryParse(args[++i], out proofPower) || proofPower < 1 || proofPower > FermatPrpProof.MaxProofPower)
                {
                    Logger<Program>.Error($"Error: --proof-power must be between 1 and {FermatPrpProof.MaxProofPower}.");
                    return 1;
                }
            }
        }

        FermatPrpBenchmark.RunFermatTest(exponent, @base, proofPath, proofPower);
        return 0;
    }

    private static int RunFermatPrpVerify(string[] args)
    {
        if (args.Length == 0 || string.IsNullOrWhiteSpace(args[0]))
        {
            Logger<Program>.Error("Usage: prp-verify <proof-path>");
            return 1;
        }

        return FermatPrpBenchmark.VerifyProofFile(args[0]) ? 0 : 1;
    }

    private static int RunBbp(string[] args)
    {
        var offset = 0;
        var count = 16;

        if (args.Length > 0 && int.TryParse(args[0], out var o))
        {
            offset = o;
        }

        if (args.Length > 1 && int.TryParse(args[1], out var c))
        {
            count = c;
        }

        Logger<Program>.Info(
            $"Extracting {count} hexadecimal digits of Pi starting at position {offset} (BBP Algorithm)...");
        var sw = Stopwatch.StartNew();
        var hex = BbpAlgorithm.ExtractHexDigits(offset, count);
        sw.Stop();

        Logger<Program>.Info($"Hex Digits : {hex}");
        Logger<Program>.Info($"Time       : {sw.ElapsedMilliseconds} ms");
        return 0;
    }

    private static bool LooksLikeDigits(string s) => TryParseDigits(s, out _);

    private static int ParseDigits(string s, int defaultDigits = 10000) =>
        TryParseDigits(s, out var digits) ? digits : defaultDigits;

    private static bool TryParseDigits(string? s, out int result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(s))
        {
            return false;
        }

        var span = s.AsSpan().Trim();
        if (span.Length == 0)
        {
            return false;
        }

        double multiplier;
        ReadOnlySpan<char> numberSpan;
        switch (char.ToUpperInvariant(span[^1]))
        {
            case 'K':
                multiplier = 1_000.0;
                numberSpan = span[..^1];
                break;
            case 'M':
                multiplier = 1_000_000.0;
                numberSpan = span[..^1];
                break;
            case 'G':
                multiplier = 1_000_000_000.0;
                numberSpan = span[..^1];
                break;
            default:
                multiplier = 1.0;
                numberSpan = span;
                break;
        }

        Span<char> cleaned = stackalloc char[numberSpan.Length];
        var len = 0;
        foreach (var c in numberSpan)
        {
            if (c is not ('_' or ','))
            {
                cleaned[len++] = c;
            }
        }

        if (double.TryParse(cleaned[..len].ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
        {
            result = (int)(val * multiplier);
            return true;
        }

        return false;
    }
}
