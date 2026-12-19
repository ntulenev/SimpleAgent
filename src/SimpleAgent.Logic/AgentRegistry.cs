using SimpleAgent.Abstractions;
using SimpleAgent.Models.Teams;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Logic;

/// <summary>Defines the specialist catalog for reviewed research tasks.</summary>
internal sealed class AgentRegistry : IAgentRegistry
{
    /// <inheritdoc/>
    public AgentProfile Resolve(AgentRole role) => _profiles.TryGetValue(role, out var profile)
        ? profile : throw new ArgumentOutOfRangeException(nameof(role));

    private static readonly string[] _math = [ToolNames.CALCULATOR, ToolNames.DATE_MATH, ToolNames.UNIT_CONVERT];
    private static readonly string[] _tables = [ToolNames.JSON_LIST, ToolNames.TABLE_LIST, ToolNames.TABLE_READ,
        ToolNames.TABLE_QUERY, ToolNames.TABLE_COMPARE, ToolNames.TABLE_JOIN, ToolNames.DATA_QUERY];
    private static readonly IReadOnlyDictionary<AgentRole, AgentProfile> _profiles = new AgentProfile[]
    {
        new(AgentRole.Supervisor, "Dispatch approved steps and enforce task limits.", []),
        new(AgentRole.Planner, "Divide the brief into bounded research questions.", []),
        new(AgentRole.Researcher, "Investigate the assigned question using approved local evidence.",
            [.. _math, ToolNames.LIBRARY_SEARCH, ToolNames.LIBRARY_READ, ToolNames.LIBRARY_FOLLOW,
                ToolNames.LIBRARY_VERIFY]),
        new(AgentRole.DocumentAnalyst, "Extract precise quotations from the assigned document.",
            [.. _tables, ToolNames.READ_FILE, ToolNames.EVIDENCE_FIND, ToolNames.PDF_SEARCH, ToolNames.PDF_READ_PAGE,
                ToolNames.OCR_READ, ToolNames.INSPECT_IMAGE, ToolNames.DOCX_FIND, ToolNames.ARCHIVE_LIST,
                ToolNames.ARCHIVE_OPEN]),
        new(AgentRole.DataAnalyst, "Calculate and check quantities from the supplied evidence.", _math),
        new(AgentRole.WebResearcher, "Find public evidence and preserve source attribution.",
            [ToolNames.WEB, ToolNames.READ_WEB_PAGE, ToolNames.READ_ARCHIVED_PAGE, ToolNames.OPEN_DOCUMENT,
                ToolNames.ENTITY_LOOKUP, ToolNames.ENTITY_PATH, ToolNames.EVIDENCE_FIND, ToolNames.PDF_SEARCH,
                ToolNames.PDF_READ_PAGE, .. _tables]),
        new(AgentRole.Verifier, "Check evidence and identify gaps.", []),
        new(AgentRole.Writer, "Synthesize only supported findings and cite original evidence IDs.", []),
        new(AgentRole.Critic, "Audit the draft against the brief and supported claims.", [])
    }.ToDictionary(profile => profile.Role);
}
