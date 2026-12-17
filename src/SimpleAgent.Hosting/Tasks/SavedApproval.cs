namespace SimpleAgent.Hosting;

/// <summary>Stores the pending operation and its private attempt identity together.</summary>
/// <param name="Id">Single-use approval identifier.</param>
/// <param name="Tool">Selected tool.</param>
/// <param name="Arguments">Original JSON arguments.</param>
/// <param name="Granted">Decision when available.</param>
/// <param name="Attempt">Identity of the executing run.</param>
internal sealed record SavedApproval(Guid Id, string Tool, string Arguments, bool? Granted, Guid Attempt);
