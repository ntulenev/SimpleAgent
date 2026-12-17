using SimpleAgent.Models.Documents;

namespace SimpleAgent.Hosting;

/// <summary>Executes one planned step using its own research session and tool allowance.</summary>
internal interface IWorkStepRunner
{
    /// <summary>Returns the worker answer and the evidence observed for this step.</summary>
    /// <param name="work">Shared task progress and branch-specific allowance.</param>
    /// <param name="files">Verified input documents.</param>
    /// <param name="token">Cancels the model and tool calls.</param>
    Task<(string Answer, WorkEvidence Evidence)> RunAsync(WorkExecution work,
        IReadOnlyList<Attachment> files, CancellationToken token);
}
