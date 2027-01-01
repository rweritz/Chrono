using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Selection;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class GitChangeCollectorTest
{
    [Fact]
    public async Task CollectAsync_ShouldVerifyMergeBaseAndCollectCommittedStagedUnstagedAndUntrackedFiles()
    {
        var fakeRunner = new FakeGitProcessRunner(args =>
        {
            var joined = string.Join(' ', args);
            return joined switch
            {
                "rev-parse --verify --quiet origin/main^{commit}" => (0, "1111111111111111111111111111111111111111\n", ""),
                "merge-base origin/main HEAD" => (0, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n", ""),
                "-c core.quotepath=false diff --name-only aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa..HEAD" => (0, "src/Aion/TimeSeries.cs\n", ""),
                "-c core.quotepath=false diff --cached --name-only" => (0, "src/Aion.NodaTime/NodaTimeSeries.cs\n", ""),
                "-c core.quotepath=false diff --name-only" => (0, "tests/Aion.Test/TimeSeriesTest.cs\nsrc/Aion/TimeSeries.cs\n", ""),
                "-c core.quotepath=false ls-files --others --exclude-standard" => (0, "docs/engineering/verification-command.md\n", ""),
                _ => (1, "", $"unexpected: {joined}")
            };
        });

        var collector = new GitChangeCollector(fakeRunner);
        var result = await collector.CollectAsync("C:\\repo", explicitBaseRef: null);

        result.IsMergeBaseVerified.Should().BeTrue();
        result.BaseRef.Should().Be("origin/main");
        result.MergeBase.Should().Be("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        result.MergeBaseError.Should().BeNull();
        result.CommittedFiles.Should().Equal("src/Aion/TimeSeries.cs");
        result.StagedFiles.Should().Equal("src/Aion.NodaTime/NodaTimeSeries.cs");
        result.UnstagedFiles.Should().Equal("src/Aion/TimeSeries.cs", "tests/Aion.Test/TimeSeriesTest.cs");
        result.UntrackedFiles.Should().Equal("docs/engineering/verification-command.md");
        result.AllChangedFiles.Should().Equal(
            "docs/engineering/verification-command.md",
            "src/Aion.NodaTime/NodaTimeSeries.cs",
            "src/Aion/TimeSeries.cs",
            "tests/Aion.Test/TimeSeriesTest.cs");
    }

    [Fact]
    public async Task CollectAsync_ShouldFallbackToMainWhenOriginMainIsUnavailable()
    {
        var fakeRunner = new FakeGitProcessRunner(args =>
        {
            var joined = string.Join(' ', args);
            return joined switch
            {
                "rev-parse --verify --quiet origin/main^{commit}" => (1, "", ""),
                "rev-parse --verify --quiet main^{commit}" => (0, "2222222222222222222222222222222222222222\n", ""),
                "merge-base main HEAD" => (0, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\n", ""),
                "-c core.quotepath=false diff --name-only bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb..HEAD" => (0, "src/Aion.Formulas/Formula.cs\n", ""),
                "-c core.quotepath=false diff --cached --name-only" => (0, "", ""),
                "-c core.quotepath=false diff --name-only" => (0, "", ""),
                "-c core.quotepath=false ls-files --others --exclude-standard" => (0, "", ""),
                _ => (1, "", $"unexpected: {joined}")
            };
        });

        var collector = new GitChangeCollector(fakeRunner);
        var result = await collector.CollectAsync("C:\\repo", explicitBaseRef: null);

        result.IsMergeBaseVerified.Should().BeTrue();
        result.BaseRef.Should().Be("main");
        result.MergeBase.Should().Be("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
        result.AllChangedFiles.Should().Equal("src/Aion.Formulas/Formula.cs");
    }

    [Fact]
    public async Task CollectAsync_ShouldReportUnverifiedMergeBaseWhenExplicitOrDefaultBaseCannotResolve()
    {
        var fakeRunner = new FakeGitProcessRunner(args =>
        {
            var joined = string.Join(' ', args);
            return joined switch
            {
                "-c core.quotepath=false diff --cached --name-only" => (0, "", ""),
                "-c core.quotepath=false diff --name-only" => (0, "src/Aion/TimeSeries.cs\n", ""),
                "-c core.quotepath=false ls-files --others --exclude-standard" => (0, "", ""),
                _ => (128, "", "fatal: Not a valid object name")
            };
        });

        var collector = new GitChangeCollector(fakeRunner);
        var explicitResult = await collector.CollectAsync("C:\\repo", explicitBaseRef: "nonexistent-ref");

        explicitResult.IsMergeBaseVerified.Should().BeFalse();
        explicitResult.MergeBase.Should().BeNull();
        explicitResult.BaseRef.Should().Be("nonexistent-ref");
        explicitResult.MergeBaseError.Should().Contain("nonexistent-ref");
        explicitResult.UnstagedFiles.Should().Equal("src/Aion/TimeSeries.cs");

        var defaultResult = await collector.CollectAsync("C:\\repo", explicitBaseRef: null);
        defaultResult.IsMergeBaseVerified.Should().BeFalse();
        defaultResult.MergeBaseError.Should().Contain("origin/main").And.Contain("main");
    }

    [Fact]
    public async Task CollectAsync_ShouldDiscoverAllFourChangeCategoriesInRealGitRepository()
    {
        var scratchRoot = Path.Combine(AppContext.BaseDirectory, "git-collector-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratchRoot);
        var runner = new ProcessRunner();

        try
        {
            await RunGitAsync(runner, scratchRoot, "init", "-b", "main");
            await RunGitAsync(runner, scratchRoot, "config", "user.email", "test@example.com");
            await RunGitAsync(runner, scratchRoot, "config", "user.name", "Test User");

            WriteFile(scratchRoot, "src/Aion/Base.cs", "// base\n");
            WriteFile(scratchRoot, "src/Aion/Unstaged.cs", "// original\n");
            await RunGitAsync(runner, scratchRoot, "add", ".");
            await RunGitAsync(runner, scratchRoot, "commit", "-m", "initial");

            await RunGitAsync(runner, scratchRoot, "checkout", "-b", "feature/test");

            // 1. Committed change
            WriteFile(scratchRoot, "src/Aion/Committed.cs", "// committed\n");
            await RunGitAsync(runner, scratchRoot, "add", "src/Aion/Committed.cs");
            await RunGitAsync(runner, scratchRoot, "commit", "-m", "committed change");

            // 2. Staged change
            WriteFile(scratchRoot, "src/Aion.NodaTime/Staged.cs", "// staged\n");
            await RunGitAsync(runner, scratchRoot, "add", "src/Aion.NodaTime/Staged.cs");

            // 3. Unstaged change
            WriteFile(scratchRoot, "src/Aion/Unstaged.cs", "// edited\n");

            // 4. Untracked new file
            WriteFile(scratchRoot, "docs/NewGuide.md", "# Guide\n");

            var collector = new GitChangeCollector(runner);
            var changes = await collector.CollectAsync(scratchRoot, explicitBaseRef: "main");

            changes.IsMergeBaseVerified.Should().BeTrue();
            changes.BaseRef.Should().Be("main");
            changes.MergeBase.Should().NotBeNullOrWhiteSpace();
            changes.CommittedFiles.Should().Equal("src/Aion/Committed.cs");
            changes.StagedFiles.Should().Equal("src/Aion.NodaTime/Staged.cs");
            changes.UnstagedFiles.Should().Equal("src/Aion/Unstaged.cs");
            changes.UntrackedFiles.Should().Equal("docs/NewGuide.md");
            changes.AllChangedFiles.Should().Equal(
                "docs/NewGuide.md",
                "src/Aion.NodaTime/Staged.cs",
                "src/Aion/Committed.cs",
                "src/Aion/Unstaged.cs");
        }
        finally
        {
            TryDeleteScratch(scratchRoot);
        }
    }

    private static async Task RunGitAsync(ProcessRunner runner, string dir, params string[] args)
    {
        var result = await runner.RunAsync("git", args, dir);
        result.Command.ExitCode.Should().Be(0, $"git {string.Join(' ', args)} failed: {result.StdErr}");
    }

    private static void WriteFile(string root, string relPath, string content)
    {
        var fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private static void TryDeleteScratch(string path)
    {
        try
        {
            if (!Directory.Exists(path))
                return;
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of temp test git repo.
        }
    }

    private sealed class FakeGitProcessRunner(Func<IReadOnlyList<string>, (int ExitCode, string StdOut, string StdErr)> handler) : IProcessRunner
    {
        public Task<ProcessExecutionResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            var (exitCode, stdOut, stdErr) = handler(arguments);
            return Task.FromResult(new ProcessExecutionResult(
                new CommandRecord(fileName, arguments, workingDirectory, exitCode, TimeSpan.FromMilliseconds(5)),
                stdOut,
                stdErr));
        }
    }
}
