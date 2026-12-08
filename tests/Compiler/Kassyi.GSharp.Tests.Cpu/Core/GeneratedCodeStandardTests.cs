#nullable enable
using System.Runtime.InteropServices;
using Kassyi.GSharp.Compiler.Tasks;
using Kassyi.GSharp.Compiler.Tasks.Helpers;
using Kassyi.GSharp.Compiler.Tasks.Toolchains;
using Kassyi.GSharp.Tests.Shared.Tasks;
using Microsoft.Build.Utilities;

namespace Kassyi.GSharp.Tests.Cpu.Core;

/// <summary>
/// The generated C++ relies on the C++17 order of evaluation, so its prelude stops a compile below C++17 with a message
/// instead of letting it pass with another order.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public sealed class GeneratedCodeStandardTests
{
    private const string StandardMessage = "the generated C++ relies on the C++17 order of evaluation";

    static GeneratedCodeStandardTests()
    {
        MSBuildLocatorSetup.EnsureRegistered();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void NativePrelude_CompiledAsCpp14_FailsWithTheStandardMessage()
    {
        var host = CreateHostToolchain();
        var directory = NativeStackProbeLibrary.CreateTempDirectory("gsharp-std-cpp14-");
        try
        {
            var result = CompileObject(host, directory, host.Cpp17ToCpp14);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains(StandardMessage, result.StandardOutput + result.StandardError, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // mutant: the check compares with 201402L instead of 201703L: the C++14 test above turns red
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void NativePrelude_CompiledAsCpp17_Compiles()
    {
        var host = CreateHostToolchain();
        var directory = NativeStackProbeLibrary.CreateTempDirectory("gsharp-std-cpp17-");
        try
        {
            var result = CompileObject(host, directory, static arguments => arguments);

            Assert.True(
                result.ExitCode == 0,
                $"Failed to compile the prelude as C++17: {result.StandardOutput} {result.StandardError}");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static System.Diagnostics.ProcessStartInfo CreateStartInfo(HostToolchain host, string arguments)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = host.CompilerPath,
            Arguments = arguments
        };
        if (host.Environment is not null)
        {
            foreach (var variable in host.Environment)
            {
                startInfo.EnvironmentVariables[variable.Key] = variable.Value;
            }
        }

        return startInfo;
    }

    private static ProcessResult CompileObject(HostToolchain host, string directory, Func<string, string> adjust)
    {
        var sourcePath = Path.Combine(directory, "standard_check.cpp");
        File.WriteAllText(sourcePath, GSharpPreludeResources.Cpp);
        var objPath = Path.Combine(directory, OperatingSystem.IsWindows() ? "standard_check.obj" : "standard_check.o");
        var arguments = adjust(host.Toolchain.BuildCompileObjectArguments(sourcePath, objPath, "x64"));
        return ProcessRunner.Default.Run(CreateStartInfo(host, arguments));
    }

    private static HostToolchain CreateHostToolchain()
    {
        Skip.IfNot(
            OperatingSystem.IsWindows() || OperatingSystem.IsLinux(),
            "The native toolchains run on Windows or Linux.");
        Skip.IfNot(RuntimeInformation.ProcessArchitecture == Architecture.X64, "Checked on x86-64.");

        var log = new TaskLoggingHelper(new MockBuildEngine(), nameof(GeneratedCodeStandardTests));
        INativeToolchain toolchain = OperatingSystem.IsWindows()
            ? new MsvcToolchain(ProcessRunner.Default)
            : new GccClangToolchain(ProcessRunner.Default);
        Skip.If(
            toolchain.PrepareEnvironment(["x64"], log) != ToolchainPreparationResult.Ready,
            "C++ toolchain is not available.");

        var identity = toolchain.GetCompilerIdentity("x64");
        var compiler = !string.IsNullOrWhiteSpace(identity.Path)
            ? identity.Path
            : OperatingSystem.IsWindows() ? "cl.exe" : "g++";
        return new HostToolchain(toolchain, compiler, toolchain.GetEnvironmentVariables("x64"));
    }

    private sealed record HostToolchain(
        INativeToolchain Toolchain,
        string CompilerPath,
        Dictionary<string, string>? Environment)
    {
        // The toolchain sets C++17 itself; the test lowers that one flag and asserts that it was there to lower
        public string Cpp17ToCpp14(string arguments)
        {
#pragma warning disable RS0030 // The compiler command line is text from the toolchain, and its standard flag is what is rewritten
            var lowered = arguments.Replace("c++17", "c++14", StringComparison.Ordinal);
#pragma warning restore RS0030
            Assert.NotEqual(arguments, lowered);
            return lowered;
        }
    }
}
