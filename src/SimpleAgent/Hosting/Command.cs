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
    internal string? ReplayPath { get; init; }
    internal string? McpConfigPath { get; init; }
    internal OutputFile? Recording { get; init; }
    internal OutputFile? Report { get; init; }
    internal GaiaOptions? Evaluation { get; init; }
    internal bool Clarify { get; init; }

    internal static Command Parse(string[] args)
    {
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
            return new Command(string.Empty, false, null, evaluation.Web, evaluation.Plain) { Evaluation = evaluation };
        }

        if (args.Length == 0 || args[0] is not ("demo" or "ask"))
        {
            throw new ArgumentException("Choose 'demo', 'ask', 'replay' or 'eval gaia'. See --help for examples.");
        }

        bool demo = args[0] == "demo";
        bool web = true;
        bool plain = false;
        bool clarify = false;
        string? file = null;
        string? mcpConfigPath = null;
        OutputFile? report = null;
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
                case "--clarify" when !demo:
                    clarify = true;
                    break;
                case "--mcp-config" when !demo && mcpConfigPath is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    mcpConfigPath = args[++i];
                    ArgumentException.ThrowIfNullOrWhiteSpace(mcpConfigPath);
                    break;
                case "--record" when !demo && recording is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    recording = new OutputFile(args[++i], ".jsonl");
                    break;
                case "--out" when !demo && report is null && i + 1 < args.Length
                    && !args[i + 1].StartsWith("--", StringComparison.Ordinal):
                    report = new OutputFile(args[++i], ".md");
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

        return new(question, demo, file, web, plain)
        {
            Report = report, Recording = recording, McpConfigPath = mcpConfigPath, Clarify = clarify
        };
    }

    private const string DEMO_QUESTION =
        "According to NASA, how many moons does Mars have? At 12 prints per moon, how many prints do I need?";
}
