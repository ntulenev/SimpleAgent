namespace SimpleAgent.Skills;

/// <summary>Creates a default service for callers outside a configured host.</summary>
internal static class LocalSkillLoaderFactory
{
    internal static ISkillLoader Create() => new LocalSkillLoader();
}
