using SimpleAgent.Abstractions;
using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class ArchitectureTests
{
    [Theory]
    [InlineData(typeof(AgentTask))]
    [InlineData(typeof(IModelClient), "SimpleAgent.Models")]
    [InlineData(typeof(AgentRunner), "SimpleAgent.Abstractions", "SimpleAgent.Models")]
    public void CoreLayersUseOnlyTheirDeclaredAgentDependencies(Type type, params string[] expected)
    {
        var references = type.Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name!).ToArray();
        var agentReferences = references.Where(name => name.StartsWith("SimpleAgent", StringComparison.Ordinal));
        Assert.Equal(expected, agentReferences.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Spectre.Console", references);
        Assert.DoesNotContain("System.Net.Http", references);
        Assert.DoesNotContain("System.Text.Json", references);
    }
}
