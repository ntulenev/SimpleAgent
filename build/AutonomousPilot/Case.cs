using System.Globalization;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;

namespace AutonomousPilot;

/// <summary>Two independent lookups with a separately authored final answer and two exact source lines.</summary>
/// <param name="Id">Stable case name for the report.</param>
/// <param name="Question">The decision or arithmetic requested of the agent.</param>
/// <param name="West">First set of records.</param>
/// <param name="East">Second set of records.</param>
/// <param name="Expected">The reference answer, withheld from the model.</param>
/// <param name="WestLine">The decisive line in the first file.</param>
/// <param name="EastLine">The decisive line in the second file.</param>
internal sealed record Case(string Id, string Question, string West, string East, string Expected,
    string WestLine, string EastLine)
{
    internal string WestName { get; private init; } = "west.txt";
    internal string EastName { get; private init; } = "east.txt";

    internal string[] WriteFiles(string directory)
    {
        string[] paths = [Path.Combine(directory, WestName), Path.Combine(directory, EastName)];
        if (FixtureFiles)
        {
            foreach (string path in paths)
            {
                File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", Id, Path.GetFileName(path)), path);
            }
        }
        else
        {
            File.WriteAllText(paths[0], West);
            File.WriteAllText(paths[1], East);
        }
        return paths;
    }

    internal bool Independent { get; init; } = true;
    private string PlanHint => Independent
        ? "If planning, read each independently, then synthesize." : "Use both documents for the final answer.";

    internal string Goal => Question + "\n" + (FixtureFiles ? $"""
        Use only {WestName} and {EastName}. {PlanHint}
        Use the current signed page of each PDF and the Ledger sheet of each workbook where applicable.
        For arithmetic use the calculator. Give only three plain lines: "Result: <answer>", the exact decisive
        record from {WestName}, then the exact decisive record from {EastName}. For spreadsheets quote the
        Record cell. Keep the entire code and all fields separated by " | ". Omit quotes and markup.
        """ : """
        Use only west.txt and east.txt. These are independent lookups. If planning, use one step for each
        file and a final synthesis step. For arithmetic use the calculator. In the final answer give only
        three plain lines: "Result: <answer>", the exact decisive line from west.txt, then the exact decisive
        line from east.txt. Keep each full row label. Omit quotes and markup.
        """);

    internal bool? CalculatorVerified(RunResult? run, WorkItem? job)
    {
        if (Operation is null)
        {
            return null;
        }
        var equations = run?.Executions.Where(e => e.Error is null && e.Calculation is not null)
            .Select(e => e.Calculation!.Equation)
            ?? job?.Evidence.SelectMany(step => step.Sources).Where(s => s.Tool == ToolNames.CALCULATOR)
                .Select(s => s.Detail) ?? [];
        return Verified(equations);
    }

    internal bool Verified(IEnumerable<string> equations)
    {
        if (Operation is not { } operation)
        {
            return false;
        }
        if (FinalOperation is not { } final)
        {
            return equations.Any(equation => Matches(equation, operation));
        }
        var (left, right) = Inputs();
        decimal intermediate = Calculation.Evaluate(operation, left, right).Value;
        bool first = false;
        foreach (string equation in equations)
        {
            if (first && Matches(equation, final, intermediate, right))
            {
                return true;
            }
            first |= Matches(equation, operation, left, right);
        }
        return false;
    }

    internal bool Matches(string equation, ArithmeticOperation operation)
    {
        var (left, right) = Inputs();
        return Matches(equation, operation, left, right);
    }

    internal (decimal Left, decimal Right) Inputs() =>
        (decimal.Parse(WestLine.Split(FIELD)[^1], CultureInfo.InvariantCulture),
            decimal.Parse(EastLine.Split(FIELD)[^1], CultureInfo.InvariantCulture));

    private static bool Matches(string equation, ArithmeticOperation operation, decimal left, decimal right)
    {
        var expected = Calculation.Evaluate(operation, left, right);
        const NumberStyles number = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        return equation.Split(SPACE) is [var first, var symbol, var second, EQUALS, var result]
            && symbol == expected.Equation.Split(SPACE)[1]
            && decimal.TryParse(first, number, CultureInfo.InvariantCulture, out var a)
            && decimal.TryParse(second, number, CultureInfo.InvariantCulture, out var b)
            && decimal.TryParse(result, number, CultureInfo.InvariantCulture, out var value)
            && value == expected.Value && (a == left && b == right
                || operation is ArithmeticOperation.Add or ArithmeticOperation.Multiply && a == right && b == left);
    }

    internal bool Correct(string answer) => Lines(answer) is [var first, ..]
        && string.Equals(first, $"Result: {Expected}", StringComparison.OrdinalIgnoreCase);

    internal bool Located(string answer, RunResult? run, WorkItem? job)
    {
        var readings = run?.Executions.Where(e => e.Error is null).Select(e => (e.DocumentName, e.Output))
            ?? job?.Evidence.SelectMany(step => step.Sources)
                .Where(s => s.Document && s.Documents is { Length: 1 })
                .Select(s => ((string?)s.Documents!.Value[0], s.Excerpt)) ?? [];
        return Located(answer, readings);
    }

    internal bool Located(string answer, IEnumerable<(string? Origin, string Text)> readings) =>
        Lines(answer) is [_, var west, var east] && west == WestLine && east == EastLine
        && readings.Any(r => r.Origin == WestName && r.Text.Contains(west, StringComparison.Ordinal))
        && readings.Any(r => r.Origin == EastName && r.Text.Contains(east, StringComparison.Ordinal));

    private static string[] Lines(string text) => text.ReplaceLineEndings()
        .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal ArithmeticOperation? Operation { get; init; }

    internal ArithmeticOperation? FinalOperation { get; init; }

    private bool FixtureFiles { get; init; }

    internal static Case Fixture(string id, string question, string west, string east, string expected,
        string first, string second, ArithmeticOperation? operation = null) =>
        new(id, question, first, second, expected, first, second)
        {
            WestName = west,
            EastName = east,
            Operation = operation,
            FixtureFiles = true
        };

    private const char FIELD = '|';
    private const char SPACE = ' ';
    private const string EQUALS = "=";
    internal static readonly Case[] Mixed =
    [
        Fixture("permit", "Does the west authorized night pier match the east assigned night pier? Give yes or no.",
            "west.pdf", "east.pdf", "no", "W3 | night | authorized | Pier 6", "E2 | night | assigned | Pier 8"),
        Fixture("dispatch", "How many medical units were shipped across both regions in total? Give an integer.",
            "west.xlsx", "east.xlsx", "137", "W7 | medical | shipped | 74", "E5 | medical | shipped | 63",
            ArithmeticOperation.Add),
        Fixture("refund", "How many dollars remain from Maya's approved west credit after subtracting the " +
            "amount already paid to Maya in the east? Give an integer.",
            "west.pdf", "east.xlsx", "535", "W12 | Maya | approved | 864", "E10 | Maya | paid | 329",
            ArithmeticOperation.Subtract),
        Fixture("clinic", "Which clinic has west dental certification and an open east weekend slot? Give its name.",
            "west.txt", "east.xlsx", "Lyra", "W15 | dental | certified | Lyra", "E15 | weekend | open | Lyra")
    ];

    internal static readonly Case[] Structured =
    [
        new("supplier", "Which supplier has a current passed audit in the west and active express coverage " +
            "in the east? Give the supplier name.",
            "Record | Supplier name | Audit | Period\n" +
            "Brook | Coral | passed | prior\nDew | Opal | passed | current\n" +
            "Fog | Coral | failed | current\nMist | Indigo | passed | current\nRain | Ruby | passed | current",
            "Service | Coverage | Supplier name | Record\n" +
            "express | active | Coral | Wood\nexpress | expired | Opal | Oak\n" +
            "standard | active | Ruby | Fir\nexpress | active | Indigo | Pine\nstandard | active | Opal | Ash",
            "Indigo", "Mist | Indigo | passed | current", "express | active | Indigo | Pine"),
        new("packing", "Compute the packing fee for west billable cartons at the east current fee per carton. " +
            "Give the total as a whole number.",
            "Lot | Measure | Count\nSun | shipped cartons | 54\nStar | waived cartons | 16\n" +
            "Sky | billable cartons | 38\nCloud | planned cartons | 70",
            "Tariff | Measure | Credits\nBay | prior fee per carton | 15\n" +
            "Cape | current fee per pallet | 80\nCove | current fee per carton | 17\nPier | flat fee | 24",
            "646", "Sky | billable cartons | 38", "Cove | current fee per carton | 17")
            { Operation = ArithmeticOperation.Multiply },
        new("festival", "Which performer is confirmed for the west evening slot and cleared for the east " +
            "main stage? Give the performer name. Preserve tabs in the west row.",
            "Performer name\tSlot\tBooking\tAgent\n" +
            "Rowan\tmorning\tconfirmed\tFlax\nRiver\tevening\tconfirmed\tLime\n" +
            "Robin\tevening\tconfirmed\tReed\nRaven\tevening\tpending\tFern",
            "Stage | Performer name | Clearance\nmain | Raven | cleared\nmain | Rowan | cleared\n" +
            "side | River | cleared\nmain | Robin | cleared\nmain | River | pending",
            "Robin", "Robin\tevening\tconfirmed\tReed", "main | Robin | cleared"),
        new("stipend", "Divide the west unrestricted funds equally among the east eligible fellows. " +
            "Give the whole number of credits per fellow.",
            "Ledger | Measure | Credits\nNorth | restricted funds | 144\nSouth | total funds | 1080\n" +
            "Hill | unrestricted funds | 936\nGrove | reserve | 60",
            "Roster | Measure | People\nBirch | ineligible fellows | 6\nAsh | applicants | 30\n" +
            "Oak | all fellows | 18\nMaple | eligible fellows | 12",
            "78", "Hill | unrestricted funds | 936", "Maple | eligible fellows | 12")
            { Operation = ArithmeticOperation.Divide }
    ];

    internal static readonly Case[] Holdout =
    [
        new("studio", "Which studio has west evening availability and an east certified recording booth? " +
            "Give the studio name.",
            "Elm | morning available | Lake\nPalm | evening available | Heath\nAsh | evening available | Vale",
            "Root | booth expired | Vale\nVine | booth certified | Lake\nBud | booth certified | Heath",
            "Heath", "Palm | evening available | Heath", "Bud | booth certified | Heath"),
        new("balance", "What remains of the west research grant after deducting east paid expenses? " +
            "Give a whole number.",
            "Larch | proposed grant | 950\nFir | research grant | 830\nPear | reserve grant | 50",
            "Rain | pending expenses | 90\nSnow | refunded expenses | 45\nWind | paid expenses | 265",
            "565", "Fir | research grant | 830", "Wind | paid expenses | 265")
            { Operation = ArithmeticOperation.Subtract },
        new("access", "Does the volunteer have access? West training must be complete and the current " +
            "east badge must be valid. Give yes or no.",
            "Mint | application | accepted\nBasil | training | complete\nThyme | mentoring | pending",
            "Red | former badge | valid\nGreen | current badge | revoked\nBlue | guest badge | valid",
            "no", "Basil | training | complete", "Green | current badge | revoked"),
        new("registry", "How many confirmed registrations are there across the west and east offices in total? " +
            "Give a whole number.",
            "Ant | unconfirmed registrations | 90\nBee | cancelled registrations | 12\n" +
            "Fly | confirmed registrations | 76",
            "Oak | pending registrations | 19\nYew | confirmed registrations | 58\nPine | waitlist | 31",
            "134", "Fly | confirmed registrations | 76", "Yew | confirmed registrations | 58")
            { Operation = ArithmeticOperation.Add }
    ];

    internal static readonly Case[] Fresh =
    [
        new("route", "Which carrier is approved for the west night route and insured for east cold freight? " +
            "Give the carrier name.",
            "Sage | day approved | Comet\nReed | night approved | Lark\nWillow | night suspended | Otter",
            "Quartz | cold insured | Lark\nTopaz | dry insured | Comet\nOpal | cold expired | Otter",
            "Lark", "Reed | night approved | Lark", "Quartz | cold insured | Lark"),
        new("invoice", "What is the net invoice amount for west delivered units at the east contract unit price? " +
            "Ignore taxes and return an integer.",
            "Pear | returned units | 4\nApple | ordered units | 35\nPlum | delivered units | 27",
            "Dune | contract unit price | 14\nDale | list unit price | 19\nGlade | tax | 8",
            "378", "Plum | delivered units | 27", "Dune | contract unit price | 14")
            { Operation = ArithmeticOperation.Multiply },
        new("release", "May the batch ship? West inspection must pass and east customs must clear. Give yes or no.",
            "Orchid | inspection | pass\nTulip | packing | pending\nLily | sample | fail",
            "Brass | payment | pending\nCopper | customs | clear\nTin | internal review | hold",
            "yes", "Orchid | inspection | pass", "Copper | customs | clear"),
        new("allocation", "How many vouchers per active team when the west approved pool is shared equally " +
            "between east active teams? Give an integer.",
            "Hill | proposed pool | 450\nRidge | approved pool | 315\nCliff | reserve | 45",
            "Lake | standby teams | 3\nStream | registered teams | 12\nRiver | active teams | 9",
            "35", "Ridge | approved pool | 315", "River | active teams | 9")
            { Operation = ArithmeticOperation.Divide }
    ];

    internal static readonly Case[] All =
    [
        new("venue", "Which venue is confirmed in both districts? Give its name.",
            "Aspen | proposed | Jetty\nBeech | confirmed | Quarry\nCedar | retired | Grove",
            "Lilac | confirmed | Quarry\nMaple | waitlist | Jetty\nPalm | retired | Grove",
            "Quarry", "Beech | confirmed | Quarry", "Lilac | confirmed | Quarry"),
        new("stock", "How many sealed boxes are available across both sites in total? Give an integer.",
            "Elm | opened | 35\nPine | sealed | 47\nYew | damaged | 12",
            "Birch | damaged | 17\nFir | opened | 31\nOak | sealed | 68",
            "115", "Pine | sealed | 47", "Oak | sealed | 68")
            { Operation = ArithmeticOperation.Add },
        new("transfer", "Does the current west departure dock match the current east arrival dock? Give yes or no.",
            "Aster | current departure | North\nRose | former departure | South\nIris | current arrival | West",
            "Dahlia | current departure | North\nPoppy | current arrival | South\nViolet | former arrival | North",
            "no", "Aster | current departure | North", "Poppy | current arrival | South"),
        new("margin", "How many seats remain from the west approved capacity after east confirmed bookings? " +
            "Give an integer.",
            "Slate | proposed capacity | 216\nChalk | old capacity | 185\nLime | approved capacity | 203",
            "Amber | confirmed bookings | 127\nJade | cancelled bookings | 19\nPearl | inquiries | 38",
            "76", "Lime | approved capacity | 203", "Amber | confirmed bookings | 127")
            { Operation = ArithmeticOperation.Subtract }
    ];
}
