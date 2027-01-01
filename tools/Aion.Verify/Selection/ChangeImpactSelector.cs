using Aion.Verify.Models;
using Aion.Verify.Mutation;

namespace Aion.Verify.Selection;

public static class ChangeImpactSelector
{
    public const string CoreTestProject = "tests/Aion.Test/Aion.Test.csproj";
    public const string NodaTimeTestProject = "tests/Aion.NodaTime.Test/Aion.NodaTime.Test.csproj";
    public const string AssertionsTestProject = "tests/Aion.Assertions.Test/Aion.Assertions.Test.csproj";
    public const string NodaTimeAssertionsTestProject = "tests/Aion.NodaTime.Assertions.Test/Aion.NodaTime.Assertions.Test.csproj";
    public const string FormulasTestProject = "tests/Aion.Formulas.Test/Aion.Formulas.Test.csproj";
    public const string PostgresTestProject = "tests/Aion.EntityFrameworkCore.PostgreSQL.Test/Aion.EntityFrameworkCore.PostgreSQL.Test.csproj";
    public const string VerifyToolTestProject = "tools/Aion.Verify.Test/Aion.Verify.Test.csproj";

    public static readonly IReadOnlyList<string> AllSolutionTestProjects =
    [
        AssertionsTestProject,
        PostgresTestProject,
        FormulasTestProject,
        NodaTimeAssertionsTestProject,
        NodaTimeTestProject,
        CoreTestProject
    ];

    private static readonly string[] _arithmeticFileHints =
    [
        "TimeSeriesMath.cs",
        "NodaTimeSeriesMath.cs",
        "TimeSeries.cs",
        "TimeSeries.Metadata.cs",
        "NodaTimeSeries.cs",
        "NodaTimeSeries.Metadata.cs",
        "NumericSpanOperations.cs",
        "SortedArrayMath.cs",
        "AdaptiveWindow.Operations.cs",
        "AdaptiveBlock.cs",
        "SlotWindow.cs"
    ];

    private static readonly HashSet<string> _knownAgentOrRepoDocs = new(StringComparer.OrdinalIgnoreCase)
    {
        "AGENTS.md",
        "CONTRIBUTING.md",
        "GLOSSARY.md",
        "CHANGELOG.md",
        "CHANGELOG-Chrono.md",
        "LICENSE",
        ".gitignore",
        "skills-lock.json"
    };

    public static ChangeImpactPlan Select(
        GitChangeSet changes,
        IReadOnlyList<string> explicitTargets)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(explicitTargets);

        var normalizedTargets = explicitTargets
            .Select(GitChangeCollector.NormalizeRepoPath)
            .Where(path => path.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (!changes.IsMergeBaseVerified)
        {
            var reason = string.IsNullOrWhiteSpace(changes.MergeBaseError)
                ? "Unverified merge base; standard diff-aware verification is incomplete."
                : $"Unverified merge base: {changes.MergeBaseError}";
            return new ChangeImpactPlan(
                Changes: changes,
                ExplicitTargets: normalizedTargets,
                HasUnverifiedMergeBase: true,
                IsEmptyDiff: false,
                Broadened: false,
                UnmappedFiles: [],
                SummaryReason: reason,
                RunConfiguration: false,
                RunLean: false,
                RunRestore: false,
                RunSolutionBuild: false,
                RunPack: false,
                RunPackageConsumers: false,
                SelectedTestProjects: [],
                RunPostgresExample: false,
                RunDocs: false,
                RunVerifyToolTests: false,
                CoreChanged: false,
                GenericArithmeticChanged: false,
                TestOnlyChanges: false,
                ProductionTargets: normalizedTargets,
                Reasons:
                [
                    new SelectedCheckReason("merge-base", reason, changes.BaseRef is null ? [] : [changes.BaseRef])
                ]);
        }

        if (changes.AllChangedFiles.Count == 0 && normalizedTargets.Length == 0)
        {
            var shortBase = changes.MergeBase is { Length: > 10 } ? changes.MergeBase[..10] : changes.MergeBase ?? "unknown";
            var summary = $"No changes detected relative to merge base {shortBase} and no --target specified.";
            return new ChangeImpactPlan(
                Changes: changes,
                ExplicitTargets: [],
                HasUnverifiedMergeBase: false,
                IsEmptyDiff: true,
                Broadened: false,
                UnmappedFiles: [],
                SummaryReason: summary,
                RunConfiguration: false,
                RunLean: false,
                RunRestore: false,
                RunSolutionBuild: false,
                RunPack: false,
                RunPackageConsumers: false,
                SelectedTestProjects: [],
                RunPostgresExample: false,
                RunDocs: false,
                RunVerifyToolTests: false,
                CoreChanged: false,
                GenericArithmeticChanged: false,
                TestOnlyChanges: false,
                ProductionTargets: [],
                Reasons: []);
        }

        var builder = new PlanBuilder();

        foreach (var file in changes.AllChangedFiles)
            ClassifyPath(file, triggerLabel: file, isExplicitTarget: false, builder);

        foreach (var target in normalizedTargets)
            ClassifyPath(target, triggerLabel: $"--target:{target}", isExplicitTarget: true, builder);

        if (builder.UnmappedFiles.Count > 0)
            builder.BroadenForUnmapped();

        var hasAnyTestChange = changes.AllChangedFiles.Any(IsTestPath);
        var hasAnyNonTestChange = changes.AllChangedFiles.Any(path => !IsTestPath(path));
        var testOnlyChanges = hasAnyTestChange && !hasAnyNonTestChange;

        var summaryReason = BuildSummaryReason(changes, normalizedTargets, builder);

        return builder.Build(
            changes,
            normalizedTargets,
            summaryReason,
            testOnlyChanges);
    }

    private static void ClassifyPath(
        string rawPath,
        string triggerLabel,
        bool isExplicitTarget,
        PlanBuilder builder)
    {
        var (path, _) = isExplicitTarget
            ? MutatoTargetResolver.SplitLineRange(rawPath)
            : (rawPath, null);
        var recordedTarget = isExplicitTarget ? rawPath : path;

        // Package READMEs are executed as tutorials by scripts/docs.py.
        if (path.StartsWith("src/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith("/README.md", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectDocs("Package README tutorials are validated by DocFX and runnable examples.", triggerLabel);
            return;
        }

        // Library .csproj files affect packaging, release version metadata, and all solution suites.
        if (path.StartsWith("src/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectConfiguration("Library project version and metadata are validated by scripts/check_ci.py.", triggerLabel);
            builder.SelectPackagingAndBroadenTests("Library project file change affects packaging, NuGet consumers, and solution suites.", triggerLabel);
            if (path.StartsWith("src/Aion/", StringComparison.OrdinalIgnoreCase))
                builder.MarkCoreProduction(recordedTarget);
            return;
        }

        // Core library (src/Aion/)
        if (path.StartsWith("src/Aion/", StringComparison.OrdinalIgnoreCase))
        {
            builder.MarkCoreProduction(recordedTarget);
            if (IsArithmeticPath(path))
                builder.MarkArithmeticProduction(recordedTarget);

            builder.SelectSolutionBuild("Core library change requires fresh Release solution build.", triggerLabel);
            builder.SelectTest(CoreTestProject, null, "Core behavior, FsCheck storage properties, and Lean reference comparisons.", triggerLabel);
            builder.SelectTest(NodaTimeTestProject, null, "Dependent timestamp package and shared timestamp contracts.", triggerLabel);
            builder.SelectTest(AssertionsTestProject, null, "Dependent assertion package and shared assertion contracts.", triggerLabel);
            builder.SelectTest(NodaTimeAssertionsTestProject, null, "Dependent NodaTime assertion package and ADR 0006 PublicApiParityTest.", triggerLabel);
            builder.SelectTest(FormulasTestProject, null, "Dependent Formulas package built on Core.", triggerLabel);
            builder.SelectTest(PostgresTestProject, null, "Dependent PostgreSQL persistence package built on Core.", triggerLabel);

            if (!path.StartsWith("src/Aion/Internal/", StringComparison.OrdinalIgnoreCase))
                builder.SelectPackAndConsumers("Core public surface change affects NuGet packaging and isolated consumers.", triggerLabel);
            return;
        }

        // NodaTime library (src/Aion.NodaTime/)
        if (path.StartsWith("src/Aion.NodaTime/", StringComparison.OrdinalIgnoreCase))
        {
            builder.AddProductionTarget(path);
            if (IsArithmeticPath(path))
                builder.MarkArithmeticProduction(path);

            builder.SelectSolutionBuild("NodaTime library change requires fresh Release solution build.", triggerLabel);
            builder.SelectTest(NodaTimeTestProject, null, "NodaTime timestamp behavior and linked contracts.", triggerLabel);
            builder.SelectTest(CoreTestProject, null, "Shared timestamp contracts across native and NodaTime APIs.", triggerLabel);
            builder.SelectTest(AssertionsTestProject, null, "Shared assertion contracts across both timestamp APIs.", triggerLabel);
            builder.SelectTest(NodaTimeAssertionsTestProject, null, "NodaTime assertions and ADR 0006 PublicApiParityTest.", triggerLabel);
            builder.SelectTest(PostgresTestProject, null, "PostgreSQL tests reference Aion.NodaTime.", triggerLabel);

            if (!path.StartsWith("src/Aion.NodaTime/Internal/", StringComparison.OrdinalIgnoreCase))
                builder.SelectPackAndConsumers("NodaTime public surface change affects NuGet packaging and isolated consumers.", triggerLabel);
            return;
        }

        // Assertion libraries (post-#170: Aion.Assertions & Aion.NodaTime.Assertions)
        if (path.StartsWith("src/Aion.Assertions/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("src/Aion.NodaTime.Assertions/", StringComparison.OrdinalIgnoreCase))
        {
            builder.AddProductionTarget(path);
            builder.SelectSolutionBuild("Assertion package change requires fresh Release solution build.", triggerLabel);
            builder.SelectTest(AssertionsTestProject, null, "Native assertion contracts and behavior (post-#170 Aion.Assertions).", triggerLabel);
            builder.SelectTest(NodaTimeAssertionsTestProject, null, "NodaTime assertion contracts and ADR 0006 PublicApiParityTest.", triggerLabel);
            builder.SelectTest(CoreTestProject, null, "Core test suite consumes Aion.Assertions.", triggerLabel);
            builder.SelectTest(NodaTimeTestProject, null, "NodaTime test suite consumes Aion.NodaTime.Assertions.", triggerLabel);

            if (!path.Contains("/Internal/", StringComparison.OrdinalIgnoreCase))
                builder.SelectPackAndConsumers("Assertion package public surface change affects NuGet packaging and isolated consumers.", triggerLabel);
            return;
        }

        // Formulas library (src/Aion.Formulas/)
        if (path.StartsWith("src/Aion.Formulas/", StringComparison.OrdinalIgnoreCase))
        {
            builder.AddProductionTarget(path);
            builder.SelectSolutionBuild("Formulas library change requires fresh Release solution build.", triggerLabel);
            builder.SelectTest(FormulasTestProject, null, "Formulas evaluation and parser tests.", triggerLabel);
            builder.SelectTest(PostgresTestProject, null, "PostgreSQL tests reference Aion.Formulas.", triggerLabel);

            if (!path.StartsWith("src/Aion.Formulas/Internal/", StringComparison.OrdinalIgnoreCase))
                builder.SelectPackAndConsumers("Formulas public surface change affects NuGet packaging and isolated consumers.", triggerLabel);
            return;
        }

        // PostgreSQL library (src/Aion.EntityFrameworkCore.PostgreSQL/)
        if (path.StartsWith("src/Aion.EntityFrameworkCore.PostgreSQL/", StringComparison.OrdinalIgnoreCase))
        {
            builder.AddProductionTarget(path);
            builder.SelectSolutionBuild("PostgreSQL library change requires fresh Release solution build.", triggerLabel);
            builder.SelectTest(PostgresTestProject, null, "PostgreSQL EF Core storage integration tests.", triggerLabel);
            builder.SelectPostgresExample("PostgreSQL library change affects runnable PostgreSQL storage example.", triggerLabel);

            if (!path.StartsWith("src/Aion.EntityFrameworkCore.PostgreSQL/Internal/", StringComparison.OrdinalIgnoreCase))
                builder.SelectPackAndConsumers("PostgreSQL public surface change affects NuGet packaging and isolated consumers.", triggerLabel);
            return;
        }

        // Examples
        if (path.StartsWith("examples/PostgreSQL/", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectSolutionBuild("PostgreSQL example change requires fresh Release build.", triggerLabel);
            builder.SelectTest(PostgresTestProject, null, "Verify PostgreSQL integration alongside storage example.", triggerLabel);
            builder.SelectPostgresExample("PostgreSQL storage example changed.", triggerLabel);
            return;
        }

        if (path.StartsWith("examples/PackageContracts/", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectPackagingAndBroadenTests("Package contract consumer changed; verify pack, isolated consumers, and solution suites.", triggerLabel);
            return;
        }

        if (path.StartsWith("examples/Quickstart/", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectSolutionBuild("Quickstart example change requires fresh Release build.", triggerLabel);
            builder.SelectDocs("Quickstart sample aligns with getting-started documentation.", triggerLabel);
            return;
        }

        // Shared linked contract tests (tests/Shared/)
        if (path.StartsWith("tests/Shared/", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectSolutionBuild("Shared contract test change requires fresh Release build.", triggerLabel);
            if (path.Contains("Assertion", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("Comparison", StringComparison.OrdinalIgnoreCase))
            {
                builder.SelectTest(AssertionsTestProject, null, "Shared assertion contract linked into Aion.Assertions.Test.", triggerLabel);
                builder.SelectTest(NodaTimeAssertionsTestProject, null, "Shared assertion contract linked into Aion.NodaTime.Assertions.Test (ADR 0006).", triggerLabel);
            }
            else if (path.Contains("Calendar", StringComparison.OrdinalIgnoreCase) ||
                     path.Contains("Metadata", StringComparison.OrdinalIgnoreCase))
            {
                builder.SelectTest(CoreTestProject, null, "Shared timestamp contract linked into Aion.Test.", triggerLabel);
                builder.SelectTest(NodaTimeTestProject, null, "Shared timestamp contract linked into Aion.NodaTime.Test.", triggerLabel);
                builder.SelectTest(NodaTimeAssertionsTestProject, null, "Confirm ADR 0006 public API parity alongside shared timestamp contract.", triggerLabel);
            }
            else
            {
                builder.SelectTest(CoreTestProject, null, "Shared contract test change affects native timestamp suite.", triggerLabel);
                builder.SelectTest(NodaTimeTestProject, null, "Shared contract test change affects NodaTime timestamp suite.", triggerLabel);
                builder.SelectTest(AssertionsTestProject, null, "Shared contract test change affects native assertion suite.", triggerLabel);
                builder.SelectTest(NodaTimeAssertionsTestProject, null, "Shared contract test change affects NodaTime assertion suite and ADR 0006 parity.", triggerLabel);
            }

            return;
        }

        // Individual test projects (tests/<Project>/)
        if (path.StartsWith("tests/", StringComparison.OrdinalIgnoreCase))
        {
            if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                builder.SelectRestore("Test project file changed.", triggerLabel);
                builder.SelectConfiguration("Test project inclusion in Aion.slnx is validated by scripts/check_ci.py.", triggerLabel);
            }

            builder.SelectSolutionBuild("Test project change requires fresh Release build.", triggerLabel);

            if (path.StartsWith("tests/Aion.Test/", StringComparison.OrdinalIgnoreCase))
            {
                builder.SelectTest(CoreTestProject, null, "Core test suite changed (includes properties and Lean reference tests).", triggerLabel);
                return;
            }

            if (path.StartsWith("tests/Aion.NodaTime.Test/", StringComparison.OrdinalIgnoreCase))
            {
                builder.SelectTest(NodaTimeTestProject, null, "NodaTime test suite changed.", triggerLabel);
                return;
            }

            if (path.StartsWith("tests/Aion.Assertions.Test/", StringComparison.OrdinalIgnoreCase))
            {
                builder.SelectTest(AssertionsTestProject, null, "Native assertion test suite changed.", triggerLabel);
                builder.SelectTest(NodaTimeAssertionsTestProject, null, "Verify assertion parity across both assertion suites (ADR 0006).", triggerLabel);
                return;
            }

            if (path.StartsWith("tests/Aion.NodaTime.Assertions.Test/", StringComparison.OrdinalIgnoreCase))
            {
                builder.SelectTest(NodaTimeAssertionsTestProject, null, "NodaTime assertion and ADR 0006 parity test suite changed.", triggerLabel);
                builder.SelectTest(AssertionsTestProject, null, "Verify counterpart native assertion suite.", triggerLabel);
                return;
            }

            if (path.StartsWith("tests/Aion.Formulas.Test/", StringComparison.OrdinalIgnoreCase))
            {
                builder.SelectTest(FormulasTestProject, null, "Formulas test suite changed.", triggerLabel);
                return;
            }

            if (path.StartsWith("tests/Aion.EntityFrameworkCore.PostgreSQL.Test/", StringComparison.OrdinalIgnoreCase))
            {
                builder.SelectTest(PostgresTestProject, null, "PostgreSQL test suite changed.", triggerLabel);
                return;
            }

            // Unknown folder under tests/ -> treat as ambiguous so we broaden safely.
            builder.AddUnmapped(isExplicitTarget ? triggerLabel : path);
            return;
        }

        // Formal verification (Lean proofs and vectors)
        if (path.StartsWith("verification/", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectLean("Lean proof or reference vector change requires lake build and vector freshness check.", triggerLabel);
            builder.SelectSolutionBuild("Lean reference vectors are copied into Aion.Test during build.", triggerLabel);
            builder.SelectTest(
                CoreTestProject,
                "FullyQualifiedName~LeanReferenceTest",
                "Verify C# implementation agrees with checked-in Lean reference vectors.",
                triggerLabel);
            return;
        }

        // Documentation and DocFX tooling
        if (path.StartsWith("docs/", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("README.md", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("scripts/docs.py", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("scripts/check_docs.py", StringComparison.OrdinalIgnoreCase) ||
            path.Equals(".config/dotnet-tools.json", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectDocs("Documentation or DocFX tooling changed.", triggerLabel);
            return;
        }

        // CI configuration, solution file, and release metadata
        if (path.StartsWith(".github/workflows/", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("scripts/check_ci.py", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("release-please-config.json", StringComparison.OrdinalIgnoreCase) ||
            path.Equals(".release-please-manifest.json", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectConfiguration("CI workflow or release metadata changed.", triggerLabel);
            return;
        }

        if (path.Equals("Aion.slnx", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectConfiguration("Solution membership is validated by scripts/check_ci.py.", triggerLabel);
            builder.SelectRestore("Solution file changed.", triggerLabel);
            builder.SelectSolutionBuild("Solution file changed.", triggerLabel);
            builder.SelectAllSolutionTests("Solution file changed; run all solution test suites.", triggerLabel);
            return;
        }

        // Packaging scripts and root MSBuild / SDK props
        if (path.Equals("scripts/verify-packages.sh", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("global.json", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectPackagingAndBroadenTests("Root build, SDK, or package verification change affects packaging and all suites.", triggerLabel);
            return;
        }

        // Benchmarks
        if (path.StartsWith("benchmarks/", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectSolutionBuild("Benchmark project change must compile cleanly under Release warning policy.", triggerLabel);
            return;
        }

        // Verification runner tooling itself (tools/Aion.Verify & tools/Aion.Verify.Test)
        if (path.StartsWith("tools/Aion.Verify/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("tools/Aion.Verify.Test/", StringComparison.OrdinalIgnoreCase))
        {
            builder.SelectVerifyToolTests("Aion.Verify implementation or tests changed.", triggerLabel);
            return;
        }

        // Local agent skills and contributor markdown files
        if (path.StartsWith(".agents/", StringComparison.OrdinalIgnoreCase) ||
            _knownAgentOrRepoDocs.Contains(path))
        {
            builder.SelectConfiguration("Repository instructions or agent skills changed; confirm CI configuration stays valid.", triggerLabel);
            return;
        }

        // Anything else is ambiguous / unmapped: record it so we broaden safely instead of silently passing.
        builder.AddUnmapped(isExplicitTarget ? triggerLabel : path);
    }

    private static bool IsTestPath(string path) =>
        path.StartsWith("tests/", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("tools/Aion.Verify.Test/", StringComparison.OrdinalIgnoreCase);

    private static bool IsArithmeticPath(string path)
    {
        var colonIdx = path.IndexOf(':');
        var filePath = colonIdx > 0 ? path[..colonIdx] : path;

        if (filePath.Contains("/Operations/", StringComparison.OrdinalIgnoreCase))
            return true;

        var fileName = Path.GetFileName(filePath);
        return _arithmeticFileHints.Any(hint => fileName.Equals(hint, StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildSummaryReason(
        GitChangeSet changes,
        IReadOnlyList<string> explicitTargets,
        PlanBuilder builder)
    {
        var shortBase = changes.MergeBase is { Length: > 10 } ? changes.MergeBase[..10] : changes.MergeBase ?? "unknown";
        var parts = new List<string>
        {
            $"Diff-aware selection from {changes.BaseRef ?? "base"} ({shortBase}): {changes.AllChangedFiles.Count} changed file(s)"
        };

        if (explicitTargets.Count > 0)
            parts.Add($"{explicitTargets.Count} explicit --target path(s)");

        if (builder.Broadened)
            parts.Add($"broadened due to {builder.UnmappedFiles.Count} unmapped/ambiguous file(s)");

        return string.Join("; ", parts);
    }

    private sealed class PlanBuilder
    {
        private readonly Dictionary<string, (List<string> Reasons, HashSet<string> Triggers)> _reasons =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (string? Filter, List<string> Reasons)> _testProjects =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _productionTargets = new(StringComparer.OrdinalIgnoreCase);

        public bool RunConfiguration { get; private set; }
        public bool RunLean { get; private set; }
        public bool RunRestore { get; private set; }
        public bool RunSolutionBuild { get; private set; }
        public bool RunPack { get; private set; }
        public bool RunPackageConsumers { get; private set; }
        public bool RunPostgresExample { get; private set; }
        public bool RunDocs { get; private set; }
        public bool RunVerifyToolTests { get; private set; }
        public bool CoreChanged { get; private set; }
        public bool GenericArithmeticChanged { get; private set; }
        public bool Broadened { get; private set; }
        public List<string> UnmappedFiles { get; } = [];

        public void MarkCoreProduction(string path)
        {
            CoreChanged = true;
            _productionTargets.Add(path);
        }

        public void MarkArithmeticProduction(string path)
        {
            GenericArithmeticChanged = true;
            _productionTargets.Add(path);
        }

        public void AddProductionTarget(string path) => _productionTargets.Add(path);

        public void AddUnmapped(string path)
        {
            if (!UnmappedFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
                UnmappedFiles.Add(path);
        }

        public void SelectConfiguration(string reason, string trigger)
        {
            RunConfiguration = true;
            AddReason("configuration", reason, trigger);
        }

        public void SelectLean(string reason, string trigger)
        {
            RunLean = true;
            AddReason("lean-build", reason, trigger);
            AddReason("lean-vectors", reason, trigger);
        }

        public void SelectRestore(string reason, string trigger)
        {
            RunRestore = true;
            AddReason("restore", reason, trigger);
        }

        public void SelectSolutionBuild(string reason, string trigger)
        {
            RunSolutionBuild = true;
            AddReason("build", reason, trigger);
        }

        public void SelectPackAndConsumers(string reason, string trigger)
        {
            RunSolutionBuild = true;
            RunPack = true;
            RunPackageConsumers = true;
            AddReason("build", reason, trigger);
            AddReason("pack", reason, trigger);
            AddReason("package-consumers", reason, trigger);
        }

        public void SelectPackagingAndBroadenTests(string reason, string trigger)
        {
            SelectRestore(reason, trigger);
            SelectPackAndConsumers(reason, trigger);
            SelectAllSolutionTests(reason, trigger);
        }

        public void SelectAllSolutionTests(string reason, string trigger)
        {
            foreach (var project in AllSolutionTestProjects)
                SelectTest(project, null, reason, trigger);
        }

        public void SelectTest(string projectPath, string? filter, string reason, string trigger)
        {
            var projectName = Path.GetFileNameWithoutExtension(projectPath);
            var checkName = $"test:{projectName}";
            AddReason(checkName, reason, trigger);

            if (_testProjects.TryGetValue(projectPath, out var existing))
            {
                // Unfiltered selection always supersedes a narrower filter.
                var mergedFilter = existing.Filter is null || filter is null
                    ? null
                    : string.Equals(existing.Filter, filter, StringComparison.Ordinal)
                        ? existing.Filter
                        : null;
                if (!existing.Reasons.Contains(reason, StringComparer.Ordinal))
                    existing.Reasons.Add(reason);
                _testProjects[projectPath] = (mergedFilter, existing.Reasons);
            }
            else
            {
                _testProjects[projectPath] = (filter, [reason]);
            }
        }

        public void SelectPostgresExample(string reason, string trigger)
        {
            RunSolutionBuild = true;
            RunPostgresExample = true;
            AddReason("build", reason, trigger);
            AddReason("postgres-example", reason, trigger);
        }

        public void SelectDocs(string reason, string trigger)
        {
            RunDocs = true;
            AddReason("docs-tool-restore", reason, trigger);
            AddReason("docs", reason, trigger);
        }

        public void SelectVerifyToolTests(string reason, string trigger)
        {
            RunVerifyToolTests = true;
            AddReason("test:Aion.Verify.Test", reason, trigger);
        }

        public void BroadenForUnmapped()
        {
            Broadened = true;
            var triggerList = string.Join(", ", UnmappedFiles);
            var reason = $"Broadened to full verification because unmapped/ambiguous file(s) changed: {triggerList}.";
            foreach (var file in UnmappedFiles)
            {
                SelectConfiguration(reason, file);
                SelectLean(reason, file);
                SelectRestore(reason, file);
                SelectSolutionBuild(reason, file);
                SelectPackAndConsumers(reason, file);
                SelectAllSolutionTests(reason, file);
                SelectPostgresExample(reason, file);
                SelectDocs(reason, file);
            }
        }

        private void AddReason(string checkName, string reason, string trigger)
        {
            if (!_reasons.TryGetValue(checkName, out var entry))
            {
                entry = ([], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                _reasons[checkName] = entry;
            }

            if (!entry.Reasons.Contains(reason, StringComparer.Ordinal))
                entry.Reasons.Add(reason);
            entry.Triggers.Add(trigger);
        }

        public ChangeImpactPlan Build(
            GitChangeSet changes,
            IReadOnlyList<string> explicitTargets,
            string summaryReason,
            bool testOnlyChanges)
        {
            var orderedTests = _testProjects
                .OrderBy(kvp => Path.GetFileNameWithoutExtension(kvp.Key), StringComparer.OrdinalIgnoreCase)
                .Select(kvp => new SelectedTestProject(
                    ProjectPath: kvp.Key,
                    Filter: kvp.Value.Filter,
                    Reason: string.Join(" ", kvp.Value.Reasons)))
                .ToArray();

            var orderedReasons = _reasons
                .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kvp => new SelectedCheckReason(
                    CheckName: kvp.Key,
                    Reason: string.Join(" ", kvp.Value.Reasons),
                    TriggeredBy: kvp.Value.Triggers.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToArray()))
                .ToArray();

            return new ChangeImpactPlan(
                Changes: changes,
                ExplicitTargets: explicitTargets,
                HasUnverifiedMergeBase: false,
                IsEmptyDiff: false,
                Broadened: Broadened,
                UnmappedFiles: UnmappedFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray(),
                SummaryReason: summaryReason,
                RunConfiguration: RunConfiguration,
                RunLean: RunLean,
                RunRestore: RunRestore,
                RunSolutionBuild: RunSolutionBuild,
                RunPack: RunPack,
                RunPackageConsumers: RunPackageConsumers,
                SelectedTestProjects: orderedTests,
                RunPostgresExample: RunPostgresExample,
                RunDocs: RunDocs,
                RunVerifyToolTests: RunVerifyToolTests,
                CoreChanged: CoreChanged,
                GenericArithmeticChanged: GenericArithmeticChanged,
                TestOnlyChanges: testOnlyChanges,
                ProductionTargets: _productionTargets.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray(),
                Reasons: orderedReasons);
        }
    }
}
