using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Reserves one transcription only after validating the selected voice note and arguments.</summary>
internal static class TranscriptionFunction
{
    internal static async Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment,
        AttachmentAllowance allowance, ITranscriptionClient? client, CancellationToken token)
    {
        if (attachment?.Audio is not { } audio || client is null)
        {
            return ToolExecution.Failed(call, "Audio transcription requires a voice note.");
        }

        try
        {
            using var args = ToolArguments.Parse(call.Arguments);
            if (args.RootElement.ValueKind != JsonValueKind.Object || args.RootElement.EnumerateObject().Any())
            {
                return ToolExecution.Failed(call, "Audio transcription takes an empty arguments object.");
            }
        }
        catch (JsonException)
        {
            return ToolExecution.Failed(call, "Invalid JSON transcription arguments.");
        }

        if (!allowance.TryStartTranscription())
        {
            return ToolExecution.Failed(call, "The single transcription attempt for this task has already been used.");
        }

        return await client.TranscribeAsync(call, audio, token);
    }
}
