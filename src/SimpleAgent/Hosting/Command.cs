using SimpleAgent.Evaluation;
using SimpleAgent.Storage;

namespace SimpleAgent.Hosting;

/// <summary>Describes a single terminal invocation and its permitted tools.</summary>
/// <param name="Question">The task to submit.</param>
/// <param name="Demo">Whether to replay the bundled Responses stream.</param>
/// <param name="File">The one attachment the user selected.</param>
/// <param name="Web">Whether to offer hosted web search.</param>
/// <param name="Plain">Whether to disable terminal animation and color.</param>
internal sealed record Command(string Question, bool Demo, string? File, bool Web, bool Plain)
{
    internal (string Before, string After)? Comparison { get; init; }
    internal string? ReplayPath { get; init; }
    internal string? McpConfigPath { get; init; }
    internal OutputFile? Recording { get; init; }
    internal OutputFile? Report { get; init; }
    internal GaiaOptions? Evaluation { get; init; }
    internal bool Clarify { get; init; }
    internal string? MemoryProfile { get; init; }
    internal WorkCommand? Work { get; init; }
    internal MemoryCommand? Memory { get; init; }
    internal string? Checkpoint { get; init; }
    internal bool Resume { get; init; }
    internal int? PauseAfter { get; init; }
    internal bool Auto { get; init; }
    internal bool Team { get; init; }
    internal bool Workflow { get; init; }
    internal string? SkillDirectory { get; init; }
    internal bool Subscription { get; init; }
    internal bool Interactive { get; init; }
    internal bool Plan { get; init; }
    internal string? SessionName { get; init; }

    internal static Command Parse(string[] args)
    {
        if (args is ["chatgpt", .. var chat])
        {
            var command = chat is [] ? new Command("", false, null, true, true) { Interactive = true }
                : Parse(chat is ["plan" or "ask" or "task", _, ..] or ["eval", "gaia", ..] ? chat : ["ask", .. chat]);
            return command with { Subscription = true };
        }
        if (args is ["task", .. var taskArgs])
        {
            var work = WorkCommand.Parse(taskArgs);
            return new Command(string.Empty, false, null, work.Live, true) { Work = work };
        }
        if (args is ["memory", var profile, .. var operation])
        {
            return new Command(string.Empty, false, null, false, true)
            {
                MemoryProfile = profile,
                Memory = MemoryCommand.Parse(operation)
            };
        }
        if (args is ["compare", ..])
        {
            if (args is not [_, var before, var after] || string.IsNullOrWhiteSpace(before)
                || string.IsNullOrWhiteSpace(after) || before.StartsWith("--", StringComparison.Ordinal)
                || after.StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException("Use compare before.jsonl after.jsonl.");
            }
            return new Command(string.Empty, false, null, false, true) { Comparison = (before, after) };
        }
        if (args is ["replay", .. var replayArgs])
        {
            string path = replayArgs switch
            {
                [var name] => name,
                [var name, "--plain"] => name,
                ["--plain", var name] => name,
                _ => throw new ArgumentException("Use replay recording.jsonl [--plain].")
            };
            if (string.IsNullOrWhiteSpace(path) || path.StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException("Supply the recording filename for replay.");
            }

            return new Command(string.Empty, false, null, false, replayArgs.Length > 1) { ReplayPath = path };
        }

        if (args is ["eval", "gaia", .. var arguments])
        {
            var evaluation = GaiaOptions.Parse(arguments);
            return new Command(string.Empty, false, null, evaluation.Web, evaluation.Plain)
            {
                Evaluation = evaluation,
                Auto = evaluation.Auto,
                Team = evaluation.Team,
                Workflow = evaluation.Workflow,
                SkillDirectory = evaluation.SkillDirectory
            };
        }

        if (args is ["plan", .. var goal])
        {
            string? planName = null;
            if (goal is ["--session", var name, .. var remaining] && !name.StartsWith("--", StringComparison.Ordinal))
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(name);
                planName = name;
                goal = remaining;
            }
            string? planSkill = null;
            if (planName is null && goal is ["--skill", var path, .. var rest]
                && !path.StartsWith("--", StringComparison.Ordinal))
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(path);
                planSkill = path;
                goal = rest;
            }
            string text = string.Join(' ', goal).Trim();
            if (text.Length == 0 || goal.Any(word => word.StartsWith("--", StringComparison.Ordinal)))
            {
                throw new ArgumentException("Use plan \"goal\" without research options.");
            }
            return new Command(text, false, null, false, true)
            {
                Plan = true,
                SessionName = planName,
                SkillDirectory = planSkill
            };
        }

        if (args.Length == 0 || args[0] is not ("demo" or "ask"))
        {
            throw new ArgumentException(
                "Choose 'demo', 'ask', 'plan', 'replay', 'compare' or 'eval gaia'. See --help.");
        }

        bool demo = args[0] == "demo";
        bool web = true;
        bool plain = false;
        bool workflow = false;
        bool team = false;
        bool auto = false;
        bool clarify = false;
        string? checkpoint = null;
        bool resume = false;
        int? pauseAfter = null;
        string? memory = null;
        string? session = null;
        string? skill = null;
        string? file = null;
        string? mcpConfigPath = null;
        string? report = null;
        OutputFile? recording = null;
        List<string> words = [];
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--plain":
                    plain = true;
                    break;
                case "--no-web" when !demo:
                    web = false;
                    break;
                case "--auto" when !demo:
                    auto = true;
                    break;
                case "--team" when !demo:
                    team = true;
                    break;
                case "--workflow" when !demo:
                    workflow = true;
                    break;
                case "--clarify" when !demo:
                    clarify = true;
                    break;
                case "--checkpoint" or "--resume" when !demo && checkpoint is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    resume = args[i] == "--resume";
                    checkpoint = args[++i];
                    ArgumentException.ThrowIfNullOrWhiteSpace(checkpoint);
                    break;
                case "--pause-after" when !demo && pauseAfter is null && i + 1 < args.Length
                    && int.TryParse(args[i + 1], out int count) && count > 0:
                    pauseAfter = count;
                    i++;
                    break;
                case "--memory" when !demo && memory is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    memory = args[++i];
                    ArgumentException.ThrowIfNullOrWhiteSpace(memory);
                    break;
                case "--session" when !demo && session is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    session = args[++i];
                    ArgumentException.ThrowIfNullOrWhiteSpace(session);
                    break;
                case "--mcp-config" when !demo && mcpConfigPath is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    mcpConfigPath = args[++i];
                    ArgumentException.ThrowIfNullOrWhiteSpace(mcpConfigPath);
                    break;
                case "--record" when recording is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    recording = new OutputFile(args[++i], ".jsonl");
                    break;
                case "--out" when !demo && report is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    report = args[++i];
                    break;
                case "--skill" when !demo && skill is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    skill = args[++i];
                    ArgumentException.ThrowIfNullOrWhiteSpace(skill);
                    break;
                case "--file" when !demo && file is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    file = args[++i];
                    ArgumentException.ThrowIfNullOrWhiteSpace(file);
                    break;
                default:
                    if (demo || args[i].StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException($"Unexpected argument '{args[i]}'. See --help.");
                    }

                    words.Add(args[i]);
                    break;
            }
        }

        string question = demo ? DEMO_QUESTION : string.Join(' ', words).Trim();
        if (question.Length == 0)
        {
            throw new ArgumentException("Supply a question after 'ask'.");
        }

        if (skill is not null && (checkpoint is not null || session is not null))
        {
            throw new ArgumentException("Use --skill without a named session, checkpoint or resume.");
        }
        if (auto && (team || workflow || report is not null || checkpoint is not null || session is not null
            || memory is not null || mcpConfigPath is not null || clarify))
        {
            throw new ArgumentException("Use --auto for standalone research without another mode or external state.");
        }
        if (team && (workflow || report is not null || checkpoint is not null || session is not null
            || memory is not null || mcpConfigPath is not null || clarify))
        {
            throw new ArgumentException("Use --team for standalone research without workflows, persistent state, " +
                "MCP, clarification or export.");
        }
        if (workflow && report is not null)
        {
            throw new ArgumentException("Verify evidence with --workflow before a separate report export.");
        }
        if (checkpoint is not null && (file is not null || session is not null || memory is not null))
        {
            throw new ArgumentException("Checkpointed research cannot use --file, --session or --memory.");
        }
        if (pauseAfter is not null && checkpoint is null)
        {
            throw new ArgumentException("--pause-after requires --checkpoint or --resume.");
        }
        return new(question, demo, file, web, plain)
        {
            Auto = auto,
            Team = team,
            Workflow = workflow,
            Resume = resume,
            Checkpoint = checkpoint,
            PauseAfter = pauseAfter,
            Report = report is null ? null : new OutputFile(report, ".md", resume),
            Recording = recording,
            McpConfigPath = mcpConfigPath,
            Clarify = clarify,
            MemoryProfile = memory,
            SessionName = session,
            SkillDirectory = skill
        };
    }

    private const string DEMO_QUESTION =
        "According to NASA, how many moons does Mars have? At 12 prints per moon, how many prints do I need?";
}
