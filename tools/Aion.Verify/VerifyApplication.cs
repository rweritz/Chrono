using Aion.Verify.Execution;
using Aion.Verify.Modes;
using Aion.Verify.Reporting;

namespace Aion.Verify;

public sealed class VerifyApplication(
    FocusedVerificationRunner focusedRunner,
    IVerificationReportFormatter reportFormatter)
{
    private readonly FocusedVerificationRunner _focusedRunner = focusedRunner ?? throw new ArgumentNullException(nameof(focusedRunner));
    private readonly IVerificationReportFormatter _reportFormatter = reportFormatter ?? throw new ArgumentNullException(nameof(reportFormatter));

    public static VerifyApplication CreateDefault()
    {
        var processRunner = new ProcessRunner();
        var environmentProbe = new EnvironmentProbe(processRunner);
        var focusedRunner = new FocusedVerificationRunner(processRunner, environmentProbe);
        return new VerifyApplication(focusedRunner, new ConsoleReportFormatter());
    }

    public async Task<int> RunAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        var parsed = CliOptions.Parse(args);
        if (parsed.IsHelp)
        {
            await stdout.WriteLineAsync(CliOptions.UsageText);
            return 0;
        }

        if (parsed.Error is not null || parsed.Focused is null)
        {
            await stderr.WriteLineAsync($"Error: {parsed.Error ?? "Invalid arguments."}");
            return 2;
        }

        var options = parsed.Focused;
        var repoRoot = ResolveRepositoryRoot(options.RepositoryRoot);
        if (!Directory.Exists(repoRoot))
        {
            await stderr.WriteLineAsync($"Error: Repository root '{repoRoot}' does not exist.");
            return 2;
        }

        var projectFullPath = Path.IsPathRooted(options.ProjectPath)
            ? Path.GetFullPath(options.ProjectPath)
            : Path.GetFullPath(Path.Combine(repoRoot, options.ProjectPath));

        if (!File.Exists(projectFullPath))
        {
            await stderr.WriteLineAsync($"Error: Test project '{projectFullPath}' does not exist.");
            return 2;
        }

        if (!projectFullPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            await stderr.WriteLineAsync($"Error: Target project '{projectFullPath}' must be a .csproj file.");
            return 2;
        }

        var report = await _focusedRunner.RunAsync(
            new FocusedVerificationRequest(
                RepositoryRoot: repoRoot,
                ProjectPath: options.ProjectPath,
                Filter: options.Filter,
                Restore: options.Restore),
            cancellationToken);

        await stdout.WriteAsync(_reportFormatter.Format(report));
        return report.ExitCode;
    }

    private static string ResolveRepositoryRoot(string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
            return Path.GetFullPath(explicitRoot);

        var current = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Aion.slnx")) ||
                Directory.Exists(Path.Combine(current.FullName, ".git")) ||
                File.Exists(Path.Combine(current.FullName, ".git")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return Directory.GetCurrentDirectory();
    }
}
