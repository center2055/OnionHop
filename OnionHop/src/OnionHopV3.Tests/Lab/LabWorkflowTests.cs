using System.Reflection;
using Xunit;

namespace OnionHopV3.Tests.Lab;

/// <summary>
/// The lab tests are skipped everywhere but in their workflow. One the workflow does not name would never
/// run, and nobody would notice.
/// </summary>
public sealed class LabWorkflowTests
{
    [Fact]
    public void The_workflow_runs_every_lab_test()
    {
        var path = Path.Combine(LabComputer.RepoRoot, ".github", "workflows", "system-settings.yml");
        if (!File.Exists(path))
        {
            return; // The macOS app is built from another repository, which may not have this workflow.
        }

        var workflow = File.ReadAllText(path);
        Assert.Contains("ONIONHOP_LAB: \"1\"", workflow);

        var labTests = typeof(LabComputer).Assembly.GetTypes()
            .Where(type => type.GetMethods().Any(method => method.GetCustomAttribute<FactAttribute>() is LabFactAttribute or LabTheoryAttribute))
            .ToList();
        Assert.NotEmpty(labTests);
        Assert.All(labTests, type => Assert.Contains($"tests: {type.Name}", workflow));
    }
}
