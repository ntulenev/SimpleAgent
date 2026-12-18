using SimpleAgent.Abstractions;
using SimpleAgent.Durability;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Terminal;

/// <summary>Reads one reply from the terminal for a model clarification question.</summary>
internal sealed class ConsoleClarification : IUserClarification, IToolApproval
{
    /// <inheritdoc/>
    public async Task<bool> ApproveAsync(FunctionCall call, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        string args = System.Text.Json.JsonSerializer.Serialize(call.Arguments);
        string pause = _canPause ? " Type pause to decide on resume." : string.Empty;
        await _output.WriteLineAsync($"Allow tool {call.Name} with arguments {args}? Type yes to allow once.{pause}");
        await _output.FlushAsync(token);
        string? reply = await Task.Run(() => _input.ReadLineAsync(token).AsTask(), token).WaitAsync(token);
        if (_canPause && string.Equals(reply?.Trim(), "pause", StringComparison.OrdinalIgnoreCase))
        {
            throw new ResearchPausedException();
        }
        return string.Equals(reply?.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Connects the clarification channel to the CLI streams.</summary>
    /// <param name="input">The stream used to read the user's reply.</param>
    /// <param name="output">The stream used to show the question.</param>
    /// <param name="canPause">Whether a durable journal can restore the pending approval.</param>
    public ConsoleClarification(TextReader input, TextWriter output, bool canPause = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        _canPause = canPause;
        _input = input;
        _output = output;
    }

    /// <inheritdoc/>
    public async Task<ToolExecution> AskAsync(FunctionCall call, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        token.ThrowIfCancellationRequested();
        string? question = InteractionText.ReadQuestion(call.Arguments);
        if (question is null)
        {
            return ToolExecution.Failed(call,
                $"Expected a one-line question of up to {InteractionText.MAX_QUESTION_LENGTH} characters.");
        }

        await _output.WriteLineAsync($"Clarification · {question}");
        await _output.WriteLineAsync("Your reply (Enter to skip):");
        await _output.FlushAsync(token);
        // Console.In can block synchronously, so let cancellation release the run independently of the read.
        string? reply = await Task.Run(() => _input.ReadLineAsync(token).AsTask(), token).WaitAsync(token);
        if (string.IsNullOrWhiteSpace(reply))
        {
            return ToolExecution.Failed(call, "The user did not provide a clarification.");
        }

        reply = reply.Trim();
        return reply.Length <= MAX_REPLY_LENGTH
            ? ToolExecution.FromClarification(call, reply)
            : ToolExecution.Failed(call, $"The user reply exceeded {MAX_REPLY_LENGTH} characters.");
    }

    private const int MAX_REPLY_LENGTH = 1024;
    private readonly bool _canPause;
    private readonly TextReader _input;
    private readonly TextWriter _output;
}
