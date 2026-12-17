using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using SimpleAgent.Abstractions;
using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Architecture")]
public sealed class ArchitectureTests
{
    [Theory]
    [InlineData(typeof(SimpleAgent.Tools.ILocalFunctionDispatcher), "SimpleAgent.Tools")]
    [InlineData(typeof(SimpleAgent.Tools.IWebReader), "SimpleAgent.Web")]
    [InlineData(typeof(SimpleAgent.Hosting.IConversationStore), "SimpleAgent.Hosting")]
    public void SharedAdaptersResolveFromTheirOriginalAssembly(Type contract, string previous)
    {
        Assert.Same(typeof(IModelClient).Assembly, contract.Assembly);
        Assert.Contains(contract, System.Reflection.Assembly.Load(previous).GetForwardedTypes());
        Assert.Same(contract, Type.GetType($"{contract.FullName}, {previous}", throwOnError: true));
    }

    [Theory]
    [InlineData(typeof(IRunJournal))]
    [InlineData(typeof(IPlanRunner))]
    public void RunContractsKeepTheirOriginalNamesAndAssemblyForwarders(Type contract)
    {
        Assert.Same(typeof(IModelClient).Assembly, contract.Assembly);
        Assert.Equal("SimpleAgent.Logic", contract.Namespace);
        Assert.Contains(contract, typeof(ResearchRunner).Assembly.GetForwardedTypes());
    }

    [Fact]
    public void OrchestrationDoesNotOpenFilesOrDiscoverLocalSkills()
    {
        // Inspect the compiler output captured before the coverage collector rewrites the loaded assembly.
        string original = Path.Combine(AppContext.BaseDirectory, "architecture", "SimpleAgent.Logic.bin");
        using var stream = File.OpenRead(original);
        using var assembly = new PEReader(stream);
        var metadata = assembly.GetMetadataReader();
        Assert.Equal(typeof(ResearchRunner).Assembly.GetName().Name,
            metadata.GetString(metadata.GetAssemblyDefinition().Name));
        var types = metadata.TypeReferences.Select(handle =>
        {
            var reference = metadata.GetTypeReference(handle);
            return metadata.GetString(reference.Namespace) + "." + metadata.GetString(reference.Name);
        });
        Assert.DoesNotContain(types, name => name is "System.IO.File" or "System.IO.Directory"
            or "System.IO.DirectoryInfo" or "System.IO.FileInfo" or "System.IO.FileStream"
            or "Microsoft.Agents.AI.AgentFileSkillsSource");
    }

    [Theory]
    [InlineData(typeof(AgentTask))]
    [InlineData(typeof(IModelClient), "SimpleAgent.Models")]
    [InlineData(typeof(ResearchRunner), "SimpleAgent.Abstractions", "SimpleAgent.Models")]
    [InlineData(typeof(SimpleAgent.Skills.LocalSkillLoader), "SimpleAgent.Abstractions", "SimpleAgent.Logic")]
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
