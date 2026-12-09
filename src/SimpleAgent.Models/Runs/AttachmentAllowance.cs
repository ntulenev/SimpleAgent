using SimpleAgent.Models.Tools;

namespace SimpleAgent.Models.Runs;

/// <summary>Limits the attachment content submitted across all tool calls in a single task.</summary>
public sealed class AttachmentAllowance
{
    /// <summary>Checks an observed result against the remaining allowance before returning it to the model.</summary>
    /// <param name="result">The local function result.</param>
    public ToolExecution Admit(ToolExecution result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Image is not null)
        {
            if (_imageUsed)
            {
                return ToolExecution.Failed(result.Call, "The preview was already supplied. Use the earlier image.");
            }

            _imageUsed = true;
        }

        return result;
    }

    private bool _imageUsed;
}
