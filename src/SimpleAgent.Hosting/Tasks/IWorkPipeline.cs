using SimpleAgent.Models.Documents;

namespace SimpleAgent.Hosting;

/// <summary>Processes the pending steps of an initialized execution.</summary>
internal interface IWorkPipeline
{
    /// <summary>Runs and validates steps until the plan stops or requires input.</summary>
    /// <param name="work">Execution with verified resources and a shared budget.</param>
    /// <param name="files">Documents available to each step.</param>
    /// <param name="token">Cancels execution at the task deadline or on request.</param>
    Task<WorkItem> RunAsync(WorkExecution work, IReadOnlyList<Attachment> files, CancellationToken token);
}
