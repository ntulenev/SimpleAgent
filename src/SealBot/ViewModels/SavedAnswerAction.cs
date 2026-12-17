namespace SealBot;

/// <summary>Determines which side of a saved answer starts the new local conversation.</summary>
internal enum SavedAnswerAction
{
    Branch,
    Edit,
    Regenerate
}
