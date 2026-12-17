using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;

namespace SimpleAgent.Tests;

public sealed class ReaderFixture : IDisposable
{
    internal IDownloadDecoder Downloads => _services.GetRequiredService<IDownloadDecoder>();
    internal IArchiveMemberReader Archives => _services.GetRequiredService<IArchiveMemberReader>();
    internal IWorksheetQueryReader Worksheets => _services.GetRequiredService<IWorksheetQueryReader>();

    public void Dispose() => _services.Dispose();

    private readonly ServiceProvider _services = AgentHost.RegisterReaders(new ServiceCollection())
        .BuildServiceProvider();
}
