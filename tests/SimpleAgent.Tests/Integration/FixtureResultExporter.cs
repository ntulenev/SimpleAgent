using SimpleAgent.Hosting;

namespace SimpleAgent.Tests;

internal sealed class FixtureResultExporter : IWorkResultExporter
{
    public void Export(WorkItem item, string destination) => throw new NotSupportedException();
}
