using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Hosting;
using SimpleAgent.Skills;

namespace SealBot.Tests;

internal static class SkillFixture
{
    internal static ISkillLoader Loader => _services.GetRequiredService<ISkillLoader>();

    private static ServiceProvider Create()
    {
        var services = new ServiceCollection();
        AgentHost.RegisterSkills(services);
        return services.BuildServiceProvider();
    }

    private static readonly ServiceProvider _services = Create();
}
