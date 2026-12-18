using System.Text.Json;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Freezes the approved project context and the exact ranked files before background dispatch.</summary>
internal static class ResearchInputs
{
    internal static async Task<WorkSetup> PrepareAsync(WorkSetup setup, string goal, LibraryIndex? index,
        Func<string, bool>? approve, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        if (setup.Research is not { } brief)
        {
            throw new InvalidOperationException("Choose Deep Research to use an indexed library.");
        }
        if (index is not null)
        {
            var result = await Task.Run(() => index.SearchAsync(goal, AgentHost.StandaloneAttachments, null,
                null, null, token, expand: true), token);
            int slots = WorkItem.MAX_FILES - setup.Inputs.Count;
            var files = result.Matches.DistinctBy(hit => hit.Path).Take(slots)
                .Select(hit => new WorkFile(hit.Path, hit.Digest)).ToArray();
            if (files.Length == 0)
            {
                throw new InvalidOperationException("No matching documents or no free file slots. Refine the goal.");
            }
            setup = setup with { Knowledge = files.Select(file => file.Path).ToArray(), IndexedSources = [.. files] };
        }
        if (index is not null || brief.Project is not null)
        {
            string names = string.Join(Environment.NewLine, setup.IndexedSources.Select(file => file.Path));
            string prompt = $"Save this research context in the local task and share it with the task provider?\n" +
                $"Selected files can be read in full. Project · {brief.Project}\n{brief.Context}\n{names}";
            if (approve?.Invoke(prompt) != true)
            {
                throw new InvalidOperationException("Research inputs were not approved.");
            }
        }
        return setup;
    }

    internal static string Context(ResearchSnapshot snapshot, bool memory)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var reference = JsonSerializer.Serialize(new
        {
            memory = memory ? snapshot.Project.Details.Memory : null,
            findings = snapshot.Links.Where(link => link.Citation?.Verdict.Status == LibraryVerdict.MATCH)
                .Take(MAX_QUOTES)
                .Select(link => new { link.Citation!.Quote, link.Source!.Document, link.Source.Location })
        });
        if (reference.Length > ResearchBrief.CONTEXT_LIMIT)
        {
            throw new InvalidOperationException("Project context is too long. Reduce memory or linked conversations.");
        }
        return reference;
    }

    private const int MAX_QUOTES = 4;
}
