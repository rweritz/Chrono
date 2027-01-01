using System.Diagnostics;
using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Modes;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class FocusedVerificationIntegrationTest
{
    [Fact]
    public async Task Cli_ShouldPassAndReportDiscoveredCountsAndEnvironment()
    {
        using var workspace = await DisposableSampleWorkspace.CreateAsync();

        var result = await RunVerifyCliAsync(
            "focused",
            "--project", workspace.TestProjectRelativePath,
            "--filter", "FullyQualifiedName~Add_ReturnsSum",
            "--repo", workspace.RootPath);

        result.ExitCode.Should().Be(0, because: $"stdout:\n{result.StdOut}\nstderr:\n{result.StdErr}");
        result.StdOut.Should().Contain("Mode:            focused");
        result.StdOut.Should().Contain("Revision:");
        result.StdOut.Should().Contain(".NET SDK:");
        result.StdOut.Should().Contain("OS:");
        result.StdOut.Should().Contain("[PASS] build");
        result.StdOut.Should().Contain("[PASS] test");
        result.StdOut.Should().Contain("[NOT RUN] unselected-checks");
        result.StdOut.Should().Contain("discovered=1, passed=1, failed=0, skipped=0");
        result.StdOut.Should().Contain("Overall: PASS (exit 0)");
    }

    [Fact]
    public async Task Cli_ShouldPickUpEditAfterPassingBuildAndFailOnWrongImplementation()
    {
        using var workspace = await DisposableSampleWorkspace.CreateAsync();

        var initial = await RunVerifyCliAsync(
            "focused",
            "--project", workspace.TestProjectRelativePath,
            "--filter", "FullyQualifiedName~Add_ReturnsSum",
            "--repo", workspace.RootPath);
        initial.ExitCode.Should().Be(0, because: initial.StdOut);

        workspace.WriteCalculatorImplementation("public static int Add(int left, int right) => left - right;");

        var broken = await RunVerifyCliAsync(
            "focused",
            "--project", workspace.TestProjectRelativePath,
            "--filter", "FullyQualifiedName~Add_ReturnsSum",
            "--repo", workspace.RootPath);

        broken.ExitCode.Should().Be(1, because: broken.StdOut);
        broken.StdOut.Should().Contain("[PASS] build");
        broken.StdOut.Should().Contain("[FAIL] test");
        broken.StdOut.Should().Contain("discovered=1, passed=0, failed=1, skipped=0");
        broken.StdOut.Should().Contain("Add_ReturnsSum");
        broken.StdOut.Should().Contain("Overall: FAIL (exit 1)");

        workspace.WriteCalculatorImplementation("public static int Add(int left, int right) => left + right;");

        var restored = await RunVerifyCliAsync(
            "focused",
            "--project", workspace.TestProjectRelativePath,
            "--filter", "FullyQualifiedName~Add_ReturnsSum",
            "--repo", workspace.RootPath);

        restored.ExitCode.Should().Be(0, because: restored.StdOut);
        restored.StdOut.Should().Contain("Overall: PASS (exit 0)");
    }

    [Fact]
    public async Task Cli_ShouldBlockTestsAndNeverReuseStaleBinaryWhenBuildFails()
    {
        using var workspace = await DisposableSampleWorkspace.CreateAsync();

        var passing = await RunVerifyCliAsync(
            "focused",
            "--project", workspace.TestProjectRelativePath,
            "--filter", "FullyQualifiedName~Add_ReturnsSum",
            "--repo", workspace.RootPath);
        passing.ExitCode.Should().Be(0, because: passing.StdOut);

        workspace.WriteCalculatorImplementation("public static int Add(int left, int right) => broken_symbol;");

        var failedBuild = await RunVerifyCliAsync(
            "focused",
            "--project", workspace.TestProjectRelativePath,
            "--filter", "FullyQualifiedName~Add_ReturnsSum",
            "--repo", workspace.RootPath);

        failedBuild.ExitCode.Should().Be(1, because: failedBuild.StdOut);
        failedBuild.StdOut.Should().Contain("[FAIL] build");
        failedBuild.StdOut.Should().Contain("[BLOCKED] test");
        failedBuild.StdOut.Should().Contain("stale binaries");
        failedBuild.StdOut.Should().Contain("CS0103");
        failedBuild.StdOut.Should().Contain("Overall: FAIL (exit 1)");
    }

    [Fact]
    public async Task Cli_ShouldFailWhenFilterMatchesZeroTests()
    {
        using var workspace = await DisposableSampleWorkspace.CreateAsync();

        var result = await RunVerifyCliAsync(
            "focused",
            "--project", workspace.TestProjectRelativePath,
            "--filter", "FullyQualifiedName~DoesNotMatchAnything",
            "--repo", workspace.RootPath);

        result.ExitCode.Should().Be(1, because: result.StdOut);
        result.StdOut.Should().Contain("[PASS] build");
        result.StdOut.Should().Contain("[FAIL] test");
        result.StdOut.Should().Contain("Overall: FAIL (exit 1)");
    }

    [Fact]
    public async Task Cli_ShouldFailOnMalformedFilter()
    {
        using var workspace = await DisposableSampleWorkspace.CreateAsync();

        var result = await RunVerifyCliAsync(
            "focused",
            "--project", workspace.TestProjectRelativePath,
            "--filter", "FullyQualifiedName~(",
            "--repo", workspace.RootPath);

        result.ExitCode.Should().Be(1, because: result.StdOut);
        result.StdOut.Should().Contain("[PASS] build");
        result.StdOut.Should().Contain("[FAIL] test");
        result.StdOut.Should().Contain("Overall: FAIL (exit 1)");
    }

    [Fact]
    public async Task Cli_ShouldReportSkippedAndIncompleteWhenAllMatchedTestsAreSkipped()
    {
        using var workspace = await DisposableSampleWorkspace.CreateAsync();

        var result = await RunVerifyCliAsync(
            "focused",
            "--project", workspace.TestProjectRelativePath,
            "--filter", "FullyQualifiedName~Skipped_Case",
            "--repo", workspace.RootPath);

        result.ExitCode.Should().Be(1, because: result.StdOut);
        result.StdOut.Should().Contain("[PASS] build");
        result.StdOut.Should().Contain("[SKIPPED] test");
        result.StdOut.Should().Contain("discovered=1, passed=0, failed=0, skipped=1");
        result.StdOut.Should().Contain("Overall: INCOMPLETE (exit 1)");
    }

    [Fact]
    public async Task Cli_ShouldRejectMissingProjectFile()
    {
        using var workspace = await DisposableSampleWorkspace.CreateAsync();

        var result = await RunVerifyCliAsync(
            "focused",
            "--project", "Sample.Missing/Sample.Missing.csproj",
            "--filter", "FullyQualifiedName~Add_ReturnsSum",
            "--repo", workspace.RootPath);

        result.ExitCode.Should().Be(2);
        result.StdErr.Should().Contain("does not exist");
    }

    [Fact]
    public async Task Runner_ShouldReturnTypedVerificationReportWithCommandsAndCounts()
    {
        using var workspace = await DisposableSampleWorkspace.CreateAsync();
        var runner = new FocusedVerificationRunner(new ProcessRunner(), new EnvironmentProbe(new ProcessRunner()));

        var report = await runner.RunAsync(new FocusedVerificationRequest(
            RepositoryRoot: workspace.RootPath,
            ProjectPath: workspace.TestProjectRelativePath,
            Filter: "FullyQualifiedName~Add_ReturnsSum",
            Restore: false));

        report.OverallOutcome.Should().Be(CheckOutcome.Pass);
        report.ExitCode.Should().Be(0);
        report.Selection.Mode.Should().Be("focused");
        report.Selection.Filter.Should().Be("FullyQualifiedName~Add_ReturnsSum");
        report.Environment.SdkVersion.Should().NotBeNullOrWhiteSpace();
        report.Environment.OsDescription.Should().NotBeNullOrWhiteSpace();

        var buildCheck = report.Checks.Should().ContainSingle(c => c.Name == "build").Subject;
        buildCheck.Outcome.Should().Be(CheckOutcome.Pass);
        buildCheck.Command.Should().NotBeNull();
        buildCheck.Command!.CommandLine.Should().Contain("dotnet build");
        buildCheck.Command.CommandLine.Should().Contain("-c Release");

        var testCheck = report.Checks.Should().ContainSingle(c => c.Name == "test").Subject;
        testCheck.Outcome.Should().Be(CheckOutcome.Pass);
        testCheck.Counts.Should().Be(new TestCounts(Discovered: 1, Passed: 1, Failed: 0, Skipped: 0));
        testCheck.Command.Should().NotBeNull();
        testCheck.Command!.CommandLine.Should().Contain("RunConfiguration.TreatNoTestsAsError=true");

        var omittedCheck = report.Checks.Should().ContainSingle(c => c.Name == "unselected-checks").Subject;
        omittedCheck.Outcome.Should().Be(CheckOutcome.NotRun);
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunVerifyCliAsync(params string[] args)
    {
        var verifyDll = typeof(VerifyApplication).Assembly.Location;
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(verifyDll);
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Aion.Verify.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    private sealed class DisposableSampleWorkspace : IDisposable
    {
        public string RootPath { get; }
        public string TestProjectRelativePath => Path.Combine("Sample.Test", "Sample.Test.csproj");
        private readonly string _calculatorPath;
        private int _editCounter;

        private DisposableSampleWorkspace(string rootPath, string calculatorPath)
        {
            RootPath = rootPath;
            _calculatorPath = calculatorPath;
        }

        public static async Task<DisposableSampleWorkspace> CreateAsync()
        {
            var repoRoot = FindRepoRoot();
            var rootPath = Path.Combine(repoRoot, "artifacts", "verify-test-runs", Guid.NewGuid().ToString("N"));
            var libDir = Path.Combine(rootPath, "Sample.Lib");
            var testDir = Path.Combine(rootPath, "Sample.Test");
            Directory.CreateDirectory(libDir);
            Directory.CreateDirectory(testDir);

            File.WriteAllText(Path.Combine(libDir, "Sample.Lib.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <IsPackable>false</IsPackable>
                  </PropertyGroup>
                </Project>
                """);

            var calculatorPath = Path.Combine(libDir, "Calculator.cs");
            File.WriteAllText(calculatorPath, """
                namespace Sample.Lib;

                public static class Calculator
                {
                    public static int Add(int left, int right) => left + right;
                }
                """);

            File.WriteAllText(Path.Combine(testDir, "Sample.Test.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <IsPackable>false</IsPackable>
                    <IsTestProject>true</IsTestProject>
                  </PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Microsoft.NET.Test.Sdk" />
                    <PackageReference Include="xunit" />
                    <PackageReference Include="xunit.runner.visualstudio">
                      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
                      <PrivateAssets>all</PrivateAssets>
                    </PackageReference>
                  </ItemGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Sample.Lib\Sample.Lib.csproj" />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(testDir, "CalculatorTest.cs"), """
                using Sample.Lib;
                using Xunit;

                namespace Sample.Test;

                public class CalculatorTest
                {
                    [Fact]
                    public void Add_ReturnsSum()
                    {
                        Assert.Equal(5, Calculator.Add(2, 3));
                    }

                    [Fact(Skip = "Intentionally skipped for verification test")]
                    public void Skipped_Case()
                    {
                        Assert.Equal(0, Calculator.Add(0, 0));
                    }
                }
                """);

            var restore = await RunCommandAsync("dotnet", ["restore", Path.Combine(testDir, "Sample.Test.csproj")], rootPath);
            if (restore.ExitCode != 0)
                throw new InvalidOperationException($"Failed to restore sample workspace:\n{restore.StdOut}\n{restore.StdErr}");

            return new DisposableSampleWorkspace(rootPath, calculatorPath);
        }

        public void WriteCalculatorImplementation(string methodBody)
        {
            File.WriteAllText(_calculatorPath, $$"""
                namespace Sample.Lib;

                public static class Calculator
                {
                    {{methodBody}}
                }
                """);
            // Ensure filesystem timestamp advances monotonically so MSBuild incremental build observes rapid edits.
            _editCounter++;
            File.SetLastWriteTimeUtc(_calculatorPath, DateTime.UtcNow.AddSeconds(2 * _editCounter));
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(RootPath))
                    Directory.Delete(RootPath, recursive: true);
            }
            catch
            {
                // Best-effort cleanup of disposable test workspace.
            }
        }

        private static string FindRepoRoot()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current is not null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Aion.slnx")))
                    return current.FullName;
                current = current.Parent;
            }

            throw new InvalidOperationException("Could not locate repository root containing Aion.slnx.");
        }

        private static async Task<(int ExitCode, string StdOut, string StdErr)> RunCommandAsync(
            string fileName,
            IReadOnlyList<string> args,
            string workingDirectory)
        {
            var psi = new ProcessStartInfo(fileName)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}.");
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (process.ExitCode, await stdoutTask, await stderrTask);
        }
    }
}
