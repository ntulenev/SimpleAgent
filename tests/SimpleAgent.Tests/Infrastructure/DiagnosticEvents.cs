using System.Text.Json;
using Microsoft.Extensions.Options;
using SimpleAgent.Models.Runs;
using SimpleAgent.OpenAI;
using Xunit;

namespace SimpleAgent.Tests;

internal sealed class DiagnosticEvents : IResponseProgress, IResponseDiagnostics, IContextObserver
{
    public void ContextMeasured(ContextBudget budget) => Budget = budget;
    internal ContextBudget? Budget { get; private set; }
    public void Detail(string name, string detail) { }
    public void Trace(string name, string description) => Entries.Add(name, description);
    internal Dictionary<string, string> Entries { get; } = [];
}
