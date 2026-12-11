using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Terminal;

/// <summary>Reads one reply from the terminal for a model clarification question.</summary>
internal sealed class ConsoleClarification : IUserClarification
{
    /// <summary>Connects the clarification channel to the CLI streams.</summary>
    /// <param name="input">The stream used to read the user's reply.</param>
    /// <param name="output">The stream used to show the question.</param>
    public ConsoleClarification(TextReader input, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        _input = input;
        _output = output;
    }

    /// <inheritdoc/>
    public async Task<ToolExecution> AskAsync(FunctionCall call, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string? question = ReadQuestion(call.Arguments);
        if (question is null)
        {
            return ToolExecution.Failed(call, $"Expected a one-line question of up to {MAX_QUESTION_LENGTH} characters.");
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

    internal static string? ReadQuestion(string arguments)
    {
        try
        {
            using var json = JsonDocument.Parse(arguments);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty(QUESTION_PROPERTY, out var value)
                || value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            string question = RunTrace.Clean(value.GetString()!).Trim();
            return question.Length is > 0 and <= MAX_QUESTION_LENGTH && !question.Any(char.IsControl)
                ? question
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private const string QUESTION_PROPERTY = "question";
    private const int MAX_QUESTION_LENGTH = 280;
    private const int MAX_REPLY_LENGTH = 1024;
    private readonly TextReader _input;
    private readonly TextWriter _output;
}
