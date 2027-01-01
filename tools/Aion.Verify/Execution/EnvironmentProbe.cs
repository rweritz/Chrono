using System.Runtime.InteropServices;
using Aion.Verify.Models;

namespace Aion.Verify.Execution;

public interface IEnvironmentProbe
{
    Task<EnvironmentMetadata> ProbeAsync(string repositoryRoot, CancellationToken cancellationToken = default);
}

public sealed class EnvironmentProbe(IProcessRunner processRunner) : IEnvironmentProbe
{
    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));

    public async Task<EnvironmentMetadata> ProbeAsync(string repositoryRoot, CancellationToken cancellationToken = default)
    {
        var startedAtUtc = DateTimeOffset.UtcNow;

        var revTask = TryRunAsync("git", ["rev-parse", "HEAD"], repositoryRoot, cancellationToken);
        var branchTask = TryRunAsync("git", ["rev-parse", "--abbrev-ref", "HEAD"], repositoryRoot, cancellationToken);
        var statusTask = TryRunAsync("git", ["status", "--porcelain=v1"], repositoryRoot, cancellationToken);
        var sdkTask = TryRunAsync("dotnet", ["--version"], repositoryRoot, cancellationToken);

        await Task.WhenAll(revTask, branchTask, statusTask, sdkTask);

        var revResult = await revTask;
        var branchResult = await branchTask;
        var statusResult = await statusTask;
        var sdkResult = await sdkTask;

        var isGitRepo = revResult is { Command.ExitCode: 0 } && !string.IsNullOrWhiteSpace(revResult.StdOut);
        var revision = isGitRepo ? revResult!.StdOut.Trim() : "unknown";
        var branch = isGitRepo && branchResult is { Command.ExitCode: 0 }
            ? branchResult.StdOut.Trim()
            : null;

        WorkingTreeStatus workingTree;
        if (isGitRepo && statusResult is { Command.ExitCode: 0 })
        {
            var changes = statusResult.StdOut
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd())
                .Where(line => line.Length > 0)
                .ToArray();
            workingTree = new WorkingTreeStatus(
                IsGitRepository: true,
                IsClean: changes.Length == 0,
                ChangedFiles: changes);
        }
        else
        {
            workingTree = new WorkingTreeStatus(
                IsGitRepository: false,
                IsClean: true,
                ChangedFiles: []);
        }

        var sdkVersion = sdkResult is { Command.ExitCode: 0 } && !string.IsNullOrWhiteSpace(sdkResult.StdOut)
            ? sdkResult.StdOut.Trim()
            : "unknown";

        var osDescription = $"{RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.OSArchitecture})";

        return new EnvironmentMetadata(
            Revision: revision,
            Branch: branch,
            WorkingChanges: workingTree,
            SdkVersion: sdkVersion,
            OsDescription: osDescription,
            StartedAtUtc: startedAtUtc);
    }

    private async Task<ProcessExecutionResult?> TryRunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _processRunner.RunAsync(fileName, arguments, workingDirectory, cancellationToken);
        }
        catch
        {
            return null;
        }
    }
}
