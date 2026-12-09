using SimpleAgent.Storage;

namespace SimpleAgent.Evaluation;

/// <summary>Selects a bounded batch of GAIA tasks and the submission destination.</summary>
internal sealed class GaiaOptions
{
    internal static GaiaOptions Parse(IEnumerable<string> arguments)
    {
        var options = new GaiaOptions();
        using var args = arguments.GetEnumerator();
        while (args.MoveNext())
        {
            string flag = args.Current;
            switch (flag)
            {
                case "--plain": options.Plain = true; break;
                case "--no-web": options.Web = false; break;
                case "--dataset": options.Dataset = Value(args, flag); break;
                case "--report": options.Report = new OutputFile(Value(args, flag), ".jsonl"); break;
                case "--output": options.Output = Value(args, flag); break;
                case "--limit": options.Limit = Positive(Value(args, flag), flag); break;
                case "--max-requests": options.MaxRequests = Positive(Value(args, flag), flag); break;
                case "--id": options.Ids.Add(Value(args, flag)); break;
                default: throw new ArgumentException($"Unknown evaluation option '{flag}'.");
            }
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(options.Dataset, "--dataset");
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (options.Report is { } report && Path.GetFullPath(options.Output).Equals(report.FullPath, pathComparison))
        {
            throw new ArgumentException("Choose separate paths for the GAIA submission and report.");
        }

        if (options.Ids.Count > options.Limit)
        {
            throw new ArgumentException("Increase --limit to include all requested IDs.");
        }

        return options;
    }

    private static string Value(IEnumerator<string> args, string flag) =>
        args.MoveNext() && !string.IsNullOrWhiteSpace(args.Current) && !args.Current.StartsWith("--",
            StringComparison.Ordinal) ? args.Current : throw new ArgumentException($"Missing value for {flag}.");

    private static int Positive(string value, string flag) =>
        int.TryParse(value, out int limit) && limit > 0 ? limit :
            throw new ArgumentException($"{flag} requires a positive integer.");

    internal string Dataset { get; private set; } = string.Empty;
    internal OutputFile? Report { get; private set; }
    internal string Output { get; private set; } = "gaia-answers.jsonl";
    internal bool Web { get; private set; } = true;
    internal bool Plain { get; private set; }
    internal int Limit { get; private set; } = DEFAULT_TASK_LIMIT;
    internal int MaxRequests { get; private set; } = DEFAULT_REQUEST_LIMIT;
    internal HashSet<string> Ids { get; } = new(StringComparer.Ordinal);

    private const int DEFAULT_TASK_LIMIT = 2;
    private const int DEFAULT_REQUEST_LIMIT = 8;
}
