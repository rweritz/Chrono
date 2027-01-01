using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Modes;
using Aion.Verify.Mutation;
using Aion.Verify.Reporting;
using Aion.Verify.Selection;

namespace Aion.Verify;

public sealed class VerifyApplication(
    FocusedVerificationRunner focusedRunner,
    StandardVerificationRunner standardRunner,
    FullVerificationRunner fullRunner,
    IVerificationReportFormatter consoleFormatter,
    IVerificationReportFormatter jsonFormatter,
    AdvisoryMutationRunner? advisoryMutationRunner = null,
    IVerificationReportFormatter? markdownFormatter = null,
    WeeklyVerificationRunner? weeklyVerificationRunner = null)
{
    private readonly FocusedVerificationRunner _focusedRunner = focusedRunner ?? throw new ArgumentNullException(nameof(focusedRunner));
    private readonly StandardVerificationRunner _standardRunner = standardRunner ?? throw new ArgumentNullException(nameof(standardRunner));
    private readonly FullVerificationRunner _fullRunner = fullRunner ?? throw new ArgumentNullException(nameof(fullRunner));
    private readonly IVerificationReportFormatter _consoleFormatter = consoleFormatter ?? throw new ArgumentNullException(nameof(consoleFormatter));
    private readonly IVerificationReportFormatter _jsonFormatter = jsonFormatter ?? throw new ArgumentNullException(nameof(jsonFormatter));
    private readonly AdvisoryMutationRunner? _advisoryMutationRunner = advisoryMutationRunner;
    private readonly IVerificationReportFormatter _markdownFormatter = markdownFormatter ?? new MarkdownSummaryFormatter();
    private readonly WeeklyVerificationRunner? _weeklyVerificationRunner = weeklyVerificationRunner;

    public static VerifyApplication CreateDefault()
    {
        var processRunner = new ProcessRunner();
        var environmentProbe = new EnvironmentProbe(processRunner);
        var hostEnvironment = new SystemHostEnvironment();
        var gitChangeCollector = new GitChangeCollector(processRunner);
        var mutatoRunner = new MutatoCheckRunner(processRunner);
        var strykerRunner = new StrykerArithmeticCheckRunner(processRunner);
        var mutationProvider = new CompositeMutationCheckProvider(mutatoRunner, strykerRunner);
        var focusedRunner = new FocusedVerificationRunner(processRunner, environmentProbe);
        var standardRunner = new StandardVerificationRunner(
            processRunner,
            environmentProbe,
            hostEnvironment,
            gitChangeCollector,
            mutationProvider);
        var fullRunner = new FullVerificationRunner(
            processRunner,
            environmentProbe,
            hostEnvironment,
            mutationProvider,
            gitChangeCollector);
        var advisoryMutationRunner = new AdvisoryMutationRunner(
            processRunner,
            environmentProbe,
            gitChangeCollector,
            mutatoRunner,
            strykerRunner);
        var weeklyVerificationRunner = new WeeklyVerificationRunner(
            processRunner,
            environmentProbe,
            mutatoRunner,
            strykerRunner);
        return new VerifyApplication(
            focusedRunner,
            standardRunner,
            fullRunner,
            new ConsoleReportFormatter(),
            new JsonReportFormatter(),
            advisoryMutationRunner,
            new MarkdownSummaryFormatter(),
            weeklyVerificationRunner);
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

        if (parsed.Error is not null || (parsed.Focused is null && parsed.Standard is null && parsed.Full is null && parsed.Mutation is null && parsed.Weekly is null))
        {
            await stderr.WriteLineAsync($"Error: {parsed.Error ?? "Invalid arguments."}");
            return 2;
        }

        VerificationReport report;
        if (parsed.Weekly is not null)
        {
            if (_weeklyVerificationRunner is null)
            {
                await stderr.WriteLineAsync("Error: Weekly verification runner is not configured.");
                return 2;
            }

            var weeklyOptions = parsed.Weekly;
            var weeklyRepoRoot = ResolveRepositoryRoot(weeklyOptions.RepositoryRoot);
            if (!Directory.Exists(weeklyRepoRoot))
            {
                await stderr.WriteLineAsync($"Error: Repository root '{weeklyRepoRoot}' does not exist.");
                return 2;
            }

            if (!File.Exists(Path.Combine(weeklyRepoRoot, "Aion.slnx")))
            {
                await stderr.WriteLineAsync($"Error: Repository root '{weeklyRepoRoot}' does not contain Aion.slnx.");
                return 2;
            }

            report = await _weeklyVerificationRunner.RunAsync(
                new WeeklyVerificationRequest(
                    RepositoryRoot: weeklyRepoRoot,
                    RotationSlot: weeklyOptions.RotationSlot,
                    FsCheckSamples: weeklyOptions.FsCheckSamples,
                    FsCheckSeed: weeklyOptions.FsCheckSeed,
                    KnownFailures: weeklyOptions.KnownFailures,
                    OutputDirectory: weeklyOptions.MutationOutputDirectory,
                    Timeout: weeklyOptions.MutationTimeoutSeconds is int weeklySec
                        ? TimeSpan.FromSeconds(weeklySec)
                        : null),
                cancellationToken);
        }
        else if (parsed.Mutation is not null)
        {
            if (_advisoryMutationRunner is null)
            {
                await stderr.WriteLineAsync("Error: Advisory mutation runner is not configured.");
                return 2;
            }

            var mutOptions = parsed.Mutation;
            var mutRepoRoot = ResolveRepositoryRoot(mutOptions.RepositoryRoot);
            if (!Directory.Exists(mutRepoRoot))
            {
                await stderr.WriteLineAsync($"Error: Repository root '{mutRepoRoot}' does not exist.");
                return 2;
            }

            if (!File.Exists(Path.Combine(mutRepoRoot, "Aion.slnx")))
            {
                await stderr.WriteLineAsync($"Error: Repository root '{mutRepoRoot}' does not contain Aion.slnx.");
                return 2;
            }

            report = await _advisoryMutationRunner.RunAsync(
                new AdvisoryMutationRequest(
                    RepositoryRoot: mutRepoRoot,
                    BaseRef: mutOptions.BaseRef,
                    ExplicitTargets: mutOptions.Targets,
                    KnownFailures: mutOptions.KnownFailures,
                    OutputDirectory: mutOptions.MutationOutputDirectory,
                    Timeout: mutOptions.MutationTimeoutSeconds is int mutSec
                        ? TimeSpan.FromSeconds(mutSec)
                        : null),
                cancellationToken);
        }
        else if (parsed.Full is not null)
        {
            var fullOptions = parsed.Full;
            var fullRepoRoot = ResolveRepositoryRoot(fullOptions.RepositoryRoot);
            if (!Directory.Exists(fullRepoRoot))
            {
                await stderr.WriteLineAsync($"Error: Repository root '{fullRepoRoot}' does not exist.");
                return 2;
            }

            if (!File.Exists(Path.Combine(fullRepoRoot, "Aion.slnx")))
            {
                await stderr.WriteLineAsync($"Error: Repository root '{fullRepoRoot}' does not contain Aion.slnx.");
                return 2;
            }

            report = await _fullRunner.RunAsync(
                new FullVerificationRequest(
                    RepositoryRoot: fullRepoRoot,
                    VerifyDocPackages: fullOptions.VerifyDocPackages,
                    KnownFailures: fullOptions.KnownFailures,
                    ExplicitTargets: fullOptions.Targets,
                    MutationOutputDirectory: fullOptions.MutationOutputDirectory,
                    MutationTimeout: fullOptions.MutationTimeoutSeconds is int fullSec
                        ? TimeSpan.FromSeconds(fullSec)
                        : null),
                cancellationToken);
        }
        else if (parsed.Standard is not null)
        {
            var stdOptions = parsed.Standard;
            var stdRepoRoot = ResolveRepositoryRoot(stdOptions.RepositoryRoot);
            if (!Directory.Exists(stdRepoRoot))
            {
                await stderr.WriteLineAsync($"Error: Repository root '{stdRepoRoot}' does not exist.");
                return 2;
            }

            if (!File.Exists(Path.Combine(stdRepoRoot, "Aion.slnx")))
            {
                await stderr.WriteLineAsync($"Error: Repository root '{stdRepoRoot}' does not contain Aion.slnx.");
                return 2;
            }

            report = await _standardRunner.RunAsync(
                new StandardVerificationRequest(
                    RepositoryRoot: stdRepoRoot,
                    BaseRef: stdOptions.BaseRef,
                    ExplicitTargets: stdOptions.Targets,
                    Restore: stdOptions.Restore,
                    VerifyDocPackages: stdOptions.VerifyDocPackages,
                    KnownFailures: stdOptions.KnownFailures,
                    MutationOutputDirectory: stdOptions.MutationOutputDirectory,
                    MutationTimeout: stdOptions.MutationTimeoutSeconds is int stdSec
                        ? TimeSpan.FromSeconds(stdSec)
                        : null),
                cancellationToken);
        }
        else
        {
            var options = parsed.Focused!;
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

            report = await _focusedRunner.RunAsync(
                new FocusedVerificationRequest(
                    RepositoryRoot: repoRoot,
                    ProjectPath: options.ProjectPath,
                    Filter: options.Filter,
                    Restore: options.Restore),
                cancellationToken);
        }

        await WriteReportAsync(report, parsed.Output, stdout, stderr, cancellationToken);
        return report.ExitCode;
    }

    private async Task WriteReportAsync(
        VerificationReport report,
        ReportOutputOptions output,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        var jsonToStdout = output.Format == ReportOutputFormat.Json ||
            string.Equals(output.JsonPath, "-", StringComparison.Ordinal);

        string? jsonText = null;
        if (jsonToStdout || !string.IsNullOrWhiteSpace(output.JsonPath))
            jsonText = _jsonFormatter.Format(report);

        if (!string.IsNullOrWhiteSpace(output.JsonPath) &&
            !string.Equals(output.JsonPath, "-", StringComparison.Ordinal))
        {
            var fullJsonPath = Path.GetFullPath(output.JsonPath);
            var parentDir = Path.GetDirectoryName(fullJsonPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
                Directory.CreateDirectory(parentDir);

            await File.WriteAllTextAsync(fullJsonPath, jsonText!, cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(output.SummaryPath))
        {
            var fullSummaryPath = Path.GetFullPath(output.SummaryPath);
            var parentDir = Path.GetDirectoryName(fullSummaryPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
                Directory.CreateDirectory(parentDir);

            var markdown = _markdownFormatter.Format(report);
            await File.WriteAllTextAsync(fullSummaryPath, markdown, cancellationToken);
        }

        if (jsonToStdout)
        {
            await stdout.WriteAsync(jsonText!);
        }
        else
        {
            await stdout.WriteAsync(_consoleFormatter.Format(report));
        }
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
