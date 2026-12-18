using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Logic;

/// <summary>Routes calls within one run using the permissions sent with each model turn.</summary>
internal sealed class RunToolDispatcher : IRunToolDispatcher
{
    internal RunToolDispatcher(ILocalTools local, IExternalTools? external, IUserClarification? clarification)
    {
        ArgumentNullException.ThrowIfNull(local);
        _local = local;
        _external = external;
        _clarification = clarification;
    }

    /// <inheritdoc/>
    public bool CanClarify => _clarification is not null;

    /// <inheritdoc/>
    public async Task<ToolExecution> ExecuteAsync(AgentTask turn, FunctionCall call, AttachmentAllowance allowance,
        IInteractiveWebSession? webSession, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(turn);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(allowance);
        token.ThrowIfCancellationRequested();
        if (!turn.Tools.Contains(call.Name))
        {
            return ToolExecution.Failed(call, "This tool is disabled for this turn.");
        }

        if (turn.ExternalTools.TryGetValue(call.Name, out var definition))
        {
            if (_external is null || !_external.Definitions.Contains(definition))
            {
                return ToolExecution.Failed(call, "The external tool is unavailable for this turn.");
            }

            return await _external.ExecuteAsync(call, token);
        }

        if (call.Name is ToolNames.LIBRARY_SEARCH
            or ToolNames.LIBRARY_READ
            or ToolNames.LIBRARY_FOLLOW
            or ToolNames.LIBRARY_VERIFY)
        {
            return _external is ILibraryTools library
                ? await library.RetrieveAsync(call, token)
                : ToolExecution.Failed(call, "The library is unavailable for this turn.");
        }

        if (call.Name == ToolNames.WEB)
        {
            return ToolExecution.Failed(call, "Web search is hosted by the model provider.");
        }

        if (call.Name == ToolNames.ASK_USER)
        {
            if (_clarification is not { } channel)
            {
                return ToolExecution.Failed(call, "User clarification is unavailable for this task.");
            }

            _clarification = null;
            return await channel.AskAsync(call, token);
        }

        return await _local.ExecuteAsync(call, turn.Attachment, allowance, token, webSession);
    }

    private readonly ILocalTools _local;
    private readonly IExternalTools? _external;
    private IUserClarification? _clarification;
}
