namespace SimpleAgent.Hosting;

/// <summary>Searches one local profile without changing the interactive workspace or using embeddings.</summary>
internal interface ILocalRecall
{
    /// <summary>Matches notes in the specified profile using local terms only.</summary>
    /// <param name="profile">Profile selected for the task.</param>
    /// <param name="question">Terms to look up.</param>
    IReadOnlyList<string> Recall(string profile, string question);
}
