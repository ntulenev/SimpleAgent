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
        Assert.DoesNotContain("Spectre.Console", references);
        string[] allowed =
            ["SimpleAgent.Hosting", "SimpleAgent.Abstractions", "SimpleAgent.Models", "SimpleAgent.Logic"];
        Assert.Empty(references.OfType<string>()
            .Where(name => name == "SimpleAgent" || name.StartsWith("SimpleAgent.", StringComparison.Ordinal))
            .Except(allowed));
        Assert.Equal("SimpleAgent.Abstractions", typeof(SimpleAgent.OpenAI.IResponseProgress).Assembly.GetName().Name);
        var diagnostics = typeof(SimpleAgent.OpenAI.IResponseDiagnostics);
        Assert.Equal("SimpleAgent.Abstractions", diagnostics.Assembly.GetName().Name);
    }
}
