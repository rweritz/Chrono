using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public sealed class AdvisoryMutationWorkflowTest
{
    [Fact]
    public void AdvisoryMutationWorkflow_ShouldExistAndEnforceReadOnlyAdvisoryPolicy()
    {
        var repoRoot = FindRepoRoot();
        var workflowPath = Path.Combine(repoRoot, ".github", "workflows", "mutation-advisory.yml");

        File.Exists(workflowPath).Should().BeTrue("a separate advisory PR mutation workflow must exist");

        var yaml = File.ReadAllText(workflowPath);

        // Triggers: pull_request on main + optional workflow_dispatch
        yaml.Should().Contain("pull_request:");
        yaml.Should().Contain("workflow_dispatch:");

        // Strictly read-only permissions, no secrets, no shared packaging output, no write permissions
        yaml.Should().Contain("permissions:");
        yaml.Should().Contain("contents: read");
        yaml.Should().NotContain(": write");
        yaml.Should().NotContain("secrets.");
        yaml.Should().NotContain("artifacts/packages");
        yaml.Should().NotContain("dotnet pack");

        // Full git history so merge-base verification is reliable
        yaml.Should().Contain("persist-credentials: false");
        yaml.Should().Contain("fetch-depth: 0");

        // Job timeout capped at 10 minutes with reserved budget for summary + upload
        yaml.Should().Contain("timeout-minutes: 10");
        yaml.Should().Contain("timeout-minutes: 7");
        yaml.Should().Contain("--mutation-timeout 180");

        // Always publish summary and upload artifacts even on ordinary failure or tool timeout
        yaml.Should().Contain("GITHUB_STEP_SUMMARY");
        yaml.Should().Contain("actions/upload-artifact@v4");
        yaml.Should().Contain("if: always()");

        // No mutation score threshold enforcement
        yaml.Should().NotContain("--threshold-break");
        yaml.Should().NotContain("threshold-break");
    }

    [Fact]
    public void StandardCiWorkflow_ShouldRemainIndependentFromAdvisoryMutation()
    {
        var repoRoot = FindRepoRoot();
        var ciPath = Path.Combine(repoRoot, ".github", "workflows", "ci.yml");
        File.Exists(ciPath).Should().BeTrue();

        var ciYaml = File.ReadAllText(ciPath);
        ciYaml.Should().NotContain("mutation-advisory");
        ciYaml.Should().NotContain("Aion.Verify.dll mutation");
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
