using SimpleAgent.Abstractions;

namespace SimpleAgent.Tools;

/// <summary>Supplies the synchronous dispatcher for callers constructing a standalone toolbox.</summary>
internal static class LocalDispatcherFactory
{
    internal static ILocalFunctionDispatcher Create(IWorksheetQueryReader? queries, IReportWriter? reports) =>
        new LocalFunctionDispatcher(queries, reports);
}
