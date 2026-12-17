using SimpleAgent.Abstractions;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Hosting;

/// <summary>Uses the framework approval channel to wait for a single decision from either user interface.</summary>
internal sealed class WorkConsent : IUserClarification, IToolApproval
{
    internal WorkConsent(WorkExecution work, IWorkRepository repository, IReadOnlyList<ExternalToolDefinition> tools)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(tools);
        _work = work;
        _repository = repository;
        _tools = tools;
    }

    /// <inheritdoc/>
    public async Task<bool> ApproveAsync(FunctionCall call, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        var definition = _tools.SingleOrDefault(tool => tool.Name == call.Name);
        if (definition is null || definition.Destructive || call.Arguments.Length > MAX_ARGUMENTS)
        {
            return false;
        }
        var attempt = _work.Item.Attempt == Guid.Empty ? Guid.NewGuid() : _work.Item.Attempt;
        var pending = new WorkApproval(Guid.NewGuid(), definition.Origin ?? definition.Name, call.Arguments)
        {
            Attempt = attempt
        };
        _work.Save(_work.Item with { Attempt = attempt, Approval = pending });
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var current = _repository.Read(_work.Item.Name);
                if (current.Attempt != attempt || current.Approval?.Id != pending.Id
                    || current.State != WorkState.Running)
                {
                    return false;
                }
                if (current.Approval.Granted is { } decision)
                {
                    return decision;
                }
                await Task.Delay(_interval, token);
            }
        }
        finally
        {
            _work.Save(_work.Item with { Approval = null });
        }
    }

    /// <inheritdoc/>
    public Task<ToolExecution> AskAsync(FunctionCall call, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        return Task.FromResult(ToolExecution.Failed(call, "Use the questions array to request a user decision."));
    }

    internal const int MAX_ARGUMENTS = 8192;
    private static readonly TimeSpan _interval = TimeSpan.FromMilliseconds(350);
    private readonly WorkExecution _work;
    private readonly IWorkRepository _repository;
    private readonly IReadOnlyList<ExternalToolDefinition> _tools;
}
