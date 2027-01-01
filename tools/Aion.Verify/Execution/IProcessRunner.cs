using Aion.Verify.Models;

namespace Aion.Verify.Execution;

public sealed record ProcessExecutionResult(
    CommandRecord Command,
    string StdOut,
    string StdErr);

public interface IProcessRunner
{
    Task<ProcessExecutionResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        CancellationToken cancellationToken = default);
}
