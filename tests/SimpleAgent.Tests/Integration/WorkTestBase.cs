using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Tasks;
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

public abstract class WorkTestBase : IDisposable
{
    private protected static ServiceProvider Storage(string root) =>
        AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = root }))).BuildServiceProvider();

    private protected static string Calculate() =>
        Complete("calc", Call("calc", SimpleAgent.Models.Tools.ToolNames.CALCULATOR,
            """{"operation":"multiply","left":2,"right":3}"""));

    private protected static string Finding(string id, string source, string quote, string answer = "Total 6") =>
        Complete(id, Message(JsonSerializer.Serialize(new
        {
            answer,
            fulfilled = true,
            claims = new[] { new { claim = answer, source, quote } },
            conflicts = Array.Empty<string>(),
            questions = Array.Empty<string>(),
            assumptions = Array.Empty<string>()
        })));

    private protected IHost Build(ScriptedHandler handler, int requests = 24, bool priced = false) =>
        WorkFixture.Create(_root.FullName, handler, requests, priced);

    public void Dispose() => _root.Delete(true);

    private protected const string PLAN = WorkFixture.PLAN;
    private protected readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    private protected static readonly TimeSpan _approvalTimeout = TimeSpan.FromSeconds(10);
    private protected static readonly TimeSpan _mcpTimeout = TimeSpan.FromSeconds(45);
    private protected static readonly TimeSpan _parallelTimeout = TimeSpan.FromSeconds(10);
}
