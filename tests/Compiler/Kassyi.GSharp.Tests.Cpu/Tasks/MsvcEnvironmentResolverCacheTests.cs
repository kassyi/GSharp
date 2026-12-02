#nullable enable
using System.Diagnostics;
using Kassyi.GSharp.Compiler.Tasks.Helpers;
using Kassyi.GSharp.Compiler.Tasks.Toolchains;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Tasks;

/// <summary>
/// The process-wide cache of the <c>vcvarsall.bat</c> environment keeps a result, not the exception of a resolution
/// that was cancelled or failed: the next build of the process resolves again. Its key holds the inherited
/// environment, because <c>vcvarsall.bat</c> prints the variables it inherits.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Compiler)]
public class MsvcEnvironmentResolverCacheTests
{
    static MsvcEnvironmentResolverCacheTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    private const string Vswhere = @"X:\__dummy__\vswhere.exe";

    private const string OtherVswhere = @"X:\__dummy__\other\vswhere.exe";

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetVcvarsEnvironment_FirstResolutionCancelled_ResolvesAgain()
    {
        // The entry of the cancelled resolution is not kept: the second call is not the first one's cancellation
        var runner = new CountingRunner();
        var toolchain = new MsvcToolchain(runner, disableCache: false, Vswhere);
        var architecture = NewArchitecture();

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(
            () => toolchain.GetVcvarsEnvironment(architecture, cancelled.Token));
        Assert.Equal(1, runner.Calls);

        var second = toolchain.GetVcvarsEnvironment(architecture, CancellationToken.None);

        Assert.Null(second);
        Assert.Equal(2, runner.Calls);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetVcvarsEnvironment_FirstResolutionThrows_ResolvesAgain()
    {
        var runner = new CountingRunner { ThrowOnFirstCall = true };
        var toolchain = new MsvcToolchain(runner, disableCache: false, Vswhere);
        var architecture = NewArchitecture();

        Assert.Throws<IOException>(() => toolchain.GetVcvarsEnvironment(architecture, CancellationToken.None));

        var second = toolchain.GetVcvarsEnvironment(architecture, CancellationToken.None);

        Assert.Null(second);
        Assert.Equal(2, runner.Calls);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetVcvarsEnvironment_ResolvedOnce_IsNotRunAgain()
    {
        // A result (here: no Visual Studio) is kept: the second call does not run vswhere again
        var runner = new CountingRunner();
        var toolchain = new MsvcToolchain(runner, disableCache: false, Vswhere);
        var architecture = NewArchitecture();

        Assert.Null(toolchain.GetVcvarsEnvironment(architecture, CancellationToken.None));
        Assert.Null(toolchain.GetVcvarsEnvironment(architecture, CancellationToken.None));

        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetVcvarsEnvironment_OtherVswhereOverride_ResolvesItsOwn()
    {
        // The key holds the vswhere override: the second toolchain does not get the result of the first
        var architecture = NewArchitecture();
        var firstRunner = new CountingRunner();
        var secondRunner = new CountingRunner();

        new MsvcToolchain(firstRunner, disableCache: false, Vswhere)
            .GetVcvarsEnvironment(architecture, CancellationToken.None);
        new MsvcToolchain(secondRunner, disableCache: false, OtherVswhere)
            .GetVcvarsEnvironment(architecture, CancellationToken.None);

        Assert.Equal(1, firstRunner.Calls);
        Assert.Equal(1, secondRunner.Calls);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CachedVcvars_ClChangedBetweenBuilds_ReachesCompiler()
    {
        using var ctx = new CompileTaskTestContext();
        ctx.CreateDummySource("Mod.g.cpp", "// unit 0");
        var objDir = Path.Combine(ctx.TempDir, "objs");
        var clDir = Path.Combine(ctx.TempDir, "msvc");
        Directory.CreateDirectory(clDir);
        File.WriteAllText(Path.Combine(clDir, "cl.exe"), "");

        // vcvarsall's `set` echoes the CL it inherited, as cmd.exe does
        ctx.SetEnv("CL", "/DFIRST=1");
        ctx.Runner.CmdStandardOutput = $"VCToolsVersion=14.40.0\r\nCL=/DFIRST=1\r\nPATH={clDir}";
        Assert.True(ctx.CreateCppTask(["Mod.g.cpp"], ctx.CreateMsvcToolchain(disableCache: false), objDir).Execute());

        ctx.Runner.Invocations.Clear();
        ctx.SetEnv("CL", "/DSECOND=1");
        ctx.Runner.CmdStandardOutput = $"VCToolsVersion=14.40.0\r\nCL=/DSECOND=1\r\nPATH={clDir}";
        Assert.True(ctx.CreateCppTask(["Mod.g.cpp"], ctx.CreateMsvcToolchain(disableCache: false), objDir).Execute());

        var link = Assert.Single(
            ctx.Runner.Invocations,
            i => i.FileName.Contains("cl.exe") && i.Arguments.Contains("/LD"));
        Assert.Equal("/DSECOND=1", link.EnvironmentVariables["CL"]);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CachedVcvars_ClChangedBetweenBuilds_ChangesCompilerIdentity()
    {
        // The command record reads the identity: a changed CL must change it, so that the objects are rebuilt
        using var ctx = new CompileTaskTestContext();
        var clDir = Path.Combine(ctx.TempDir, "msvc");
        Directory.CreateDirectory(clDir);
        File.WriteAllText(Path.Combine(clDir, "cl.exe"), "");

        ctx.SetEnv("CL", "/DFIRST=1");
        ctx.Runner.CmdStandardOutput = $"VCToolsVersion=14.40.0\r\nCL=/DFIRST=1\r\nPATH={clDir}";
        var first = ctx.CreateMsvcToolchain(disableCache: false).GetCompilerIdentity("x64");

        ctx.SetEnv("CL", "/DSECOND=1");
        ctx.Runner.CmdStandardOutput = $"VCToolsVersion=14.40.0\r\nCL=/DSECOND=1\r\nPATH={clDir}";
        var second = ctx.CreateMsvcToolchain(disableCache: false).GetCompilerIdentity("x64");

        Assert.NotEqual(first.Environment, second.Environment);
        Assert.Contains("CL=/DSECOND=1", second.Environment);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CachedVcvars_IncludeChangedBetweenBuilds_ReturnsTheCurrentInclude()
    {
        // vcvarsall.bat prepends its own directories to the INCLUDE it inherited
        using var ctx = new CompileTaskTestContext();
        var toolchain = ctx.CreateMsvcToolchain(disableCache: false);

        ctx.SetEnv("INCLUDE", @"X:\__dummy__\first");
        ctx.Runner.CmdStandardOutput = @"INCLUDE=X:\__dummy__\vc;X:\__dummy__\first";
        var first = toolchain.GetVcvarsEnvironment("x64");

        ctx.SetEnv("INCLUDE", @"X:\__dummy__\second");
        ctx.Runner.CmdStandardOutput = @"INCLUDE=X:\__dummy__\vc;X:\__dummy__\second";
        var second = toolchain.GetVcvarsEnvironment("x64");

        Assert.Equal(@"X:\__dummy__\vc;X:\__dummy__\first", first?["INCLUDE"]);
        Assert.Equal(@"X:\__dummy__\vc;X:\__dummy__\second", second?["INCLUDE"]);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RunVcvars_StartsCmdWithTheSnapshot()
    {
        // The environment is read once, before vswhere runs: a change made while the resolution is under way does not
        // reach cmd.exe, so that cmd.exe runs in the environment the cache key was taken from
        using var ctx = new CompileTaskTestContext();
        ctx.SetEnv("CL", "/DBEFORE=1");
        ctx.Runner.OnRun = (startInfo, _) =>
        {
            if (startInfo.FileName.EndsWith("vswhere.exe", StringComparison.OrdinalIgnoreCase))
            {
                ctx.SetEnv("CL", "/DAFTER=1");
            }
        };

        ctx.CreateMsvcToolchain(disableCache: true).GetVcvarsEnvironment("x64");

        // The change above happened: without vswhere the test would pass whatever cmd.exe gets
        Assert.Contains(
            ctx.Runner.Invocations,
            i => i.FileName.EndsWith("vswhere.exe", StringComparison.OrdinalIgnoreCase));
        var cmd = Assert.Single(
            ctx.Runner.Invocations,
            i => i.FileName.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("/DBEFORE=1", cmd.EnvironmentVariables["CL"]);
    }

    // The cache is static: each test uses an architecture of its own
    private static string NewArchitecture() => "probe_" + Guid.NewGuid().ToString("N");

    // vswhere fails with exit code 1 (no Visual Studio, so the resolution gives null) unless the token is cancelled
    // or the first call is to throw
    private sealed class CountingRunner : IProcessRunner
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public bool ThrowOnFirstCall { get; init; }

        public Task<ProcessResult> RunAsync(
            ProcessStartInfo startInfo,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Run(startInfo, cancellationToken));

        public ProcessResult Run(ProcessStartInfo startInfo, CancellationToken cancellationToken = default)
        {
            var call = Interlocked.Increment(ref _calls);
            cancellationToken.ThrowIfCancellationRequested();
            if (ThrowOnFirstCall && call == 1)
            {
                throw new IOException("vswhere could not be started");
            }

            return new ProcessResult(1, string.Empty, "no Visual Studio");
        }
    }
}
