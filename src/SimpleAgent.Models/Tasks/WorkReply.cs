namespace SimpleAgent.Hosting;

/// <summary>A user decision associated with an unfinished step.</summary>
/// <param name="Step">Original step number.</param>
/// <param name="Question">Untrusted text previously presented to the user.</param>
/// <param name="Answer">User response to apply as task context.</param>
public sealed record WorkReply(int Step, string Question, string Answer);
