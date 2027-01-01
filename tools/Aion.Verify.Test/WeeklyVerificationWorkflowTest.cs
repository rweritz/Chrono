using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public sealed class WeeklyVerificationWorkflowTest
{
    [Fact]
    public void WeeklyVerificationWorkflow_ShouldExistAndEnforceReadOnlyScheduledAdvisoryPolicy()
    {
        var repoRoot = FindRepoRoot();
        var workflowPath = Path.Combine(repoRoot, ".github", "workflows", "weekly-verification.yml");

        File.Exists(workflowPath).Should().BeTrue("a separate scheduled weekly verification workflow must exist");

        var yaml = File.ReadAllText(workflowPath);

        // Triggers: weekly schedule on default branch + manual workflow_dispatch (NEVER pull_request)
        yaml.Should().Contain("schedule:");
        yaml.Should().Contain("cron:");
        yaml.Should().Contain("workflow_dispatch:");
        yaml.Should().Contain("rotation_slot:");
        yaml.Should().Contain("fscheck_samples:");
        yaml.Should().Contain("fscheck_seed:");
        yaml.Should().Contain("mutation_timeout_seconds:");
        yaml.Should().NotContain("pull_request:");
        yaml.Should().NotContain("pull_request_target:");

        // Strictly read-only permissions, no secrets, no shared packaging output, no write permissions
        yaml.Should().Contain("permissions:");
        yaml.Should().Contain("contents: read");
        yaml.Should().NotContain(": write");
        yaml.Should().NotContain("secrets.");
        yaml.Should().NotContain("artifacts/packages");
        yaml.Should().NotContain("dotnet pack");

        // Bounded job and step timeouts reserving budget for summary + artifact upload
        yaml.Should().Contain("persist-credentials: false");
        yaml.Should().Contain("timeout-minutes: 20");
        yaml.Should().Contain("timeout-minutes: 15");
        yaml.Should().Contain("continue-on-error: true");

        // Runs Aion.Verify weekly mode with bounded FsCheck + mutation timeout
        yaml.Should().Contain("Aion.Verify.dll");
        yaml.Should().Contain("weekly");
        yaml.Should().Contain("--fscheck-samples");
        yaml.Should().Contain("--mutation-timeout");

        // Always publish summary and upload artifacts even on regression or incomplete tool run
        yaml.Should().Contain("GITHUB_STEP_SUMMARY");
        yaml.Should().Contain("actions/upload-artifact@v4");
        yaml.Should().Contain("if: always()");

        // No mutation score threshold enforcement
        yaml.Should().NotContain("--threshold-break");
        yaml.Should().NotContain("threshold-break");
    }

    [Fact]
    public void StandardCiAndAdvisoryPrWorkflows_ShouldRemainIndependentFromWeeklyVerification()
    {
        var repoRoot = FindRepoRoot();
        var ciYaml = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "ci.yml"));
        var prAdvisoryYaml = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "mutation-advisory.yml"));

        ciYaml.Should().NotContain("weekly-verification");
        ciYaml.Should().NotContain("Aion.Verify.dll weekly");
        prAdvisoryYaml.Should().NotContain("weekly-verification");
        prAdvisoryYaml.Should().NotContain("Aion.Verify.dll weekly");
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
}
