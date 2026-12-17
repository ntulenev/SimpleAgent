using Xunit;

namespace SealBot.Tests;

[Trait("Category", "Architecture")]
public sealed class DesktopBoundaryTests
{
    [Fact]
    public void DesktopRunsWithoutTheCliOrItsImplementationAdapters()
    {
        var references = typeof(MainWindow).Assembly.GetReferencedAssemblies().Select(item => item.Name);
        Assert.Contains("SimpleAgent.Hosting", references);
        Assert.DoesNotContain("SimpleAgent", references);
        Assert.DoesNotContain("Spectre.Console", references);
        Assert.DoesNotContain("SimpleAgent.Web", references);
        Assert.DoesNotContain("SimpleAgent.Documents", references);
        Assert.DoesNotContain("SimpleAgent.Mcp", references);
        Assert.DoesNotContain("SimpleAgent.Tools", references);
        Assert.DoesNotContain("SimpleAgent.Skills", references);
    }
}
