using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Hosting;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Architecture")]
public sealed class SharedRegistrationTests
{
    [Fact]
    public void FixturesResolveServicesRegisteredInTheHost()
    {
        var services = AgentHost.RegisterStorage(new ServiceCollection());
        AgentHost.RegisterSkills(services);
        AgentHost.RegisterReaders(services);
        CheckRegistrations(services);
    }

    internal static void CheckRegistrations(IServiceCollection services)
    {
        var implementations = services.Select(entry => entry.IsKeyedService
            ? entry.KeyedImplementationType?.FullName : entry.ImplementationType?.FullName)
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(implementations);
        using var file = System.IO.File.OpenRead(typeof(SharedRegistrationTests).Assembly.Location);
        using var image = new PEReader(file);
        var metadata = image.GetMetadataReader();
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference || metadata.GetString(member.Name) != ".ctor")
            {
                continue;
            }
            var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            string type = metadata.GetString(owner.Namespace) + "." + metadata.GetString(owner.Name);
            Assert.DoesNotContain(type, implementations);
        }
    }
}
