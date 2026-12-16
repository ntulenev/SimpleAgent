using System.Globalization;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;

namespace AutonomousPilot;

/// <summary>Validates an independent two-document suite before any provider request.</summary>
internal static class ReleaseSuite
{
    internal static async Task VerifyAsync(string root, bool live, Case[] cases,
        IReadOnlyDictionary<string, string>? routes)
    {
        if (cases.Length != CASE_COUNT || cases.Select(sample => sample.Id).Distinct().Count() != CASE_COUNT)
        {
            throw new InvalidDataException("A release round requires twelve distinct cases.");
        }
        foreach (var sample in cases)
        {
            string[] paths = sample.WriteFiles(Directory.CreateDirectory(Path.Combine(root, sample.Id)).FullName);
            await CheckRecordAsync(paths[0], sample.WestLine);
            await CheckRecordAsync(paths[1], sample.EastLine);
            CheckArithmetic(sample);
        }
        var manifest = new
        {
            run = Guid.NewGuid(),
            build = typeof(ReleaseSuite).Module.ModuleVersionId,
            agent = typeof(AgentHost).Module.ModuleVersionId,
            live,
            routes
        };
        await File.WriteAllTextAsync(Path.Combine(root, MANIFEST), System.Text.Json.JsonSerializer.Serialize(manifest));
    }

    private static async Task CheckRecordAsync(string path, string expected)
    {
        Attachment file = await AgentHost.LoadAttachmentAsync(path, default);
        IEnumerable<string> records;
        if (file.Pdf is { CurrentSignedPage: int page } pdf)
        {
            records = DocumentRecords.Read(ToolNames.PDF_READ_PAGE, pdf.ReadPage(page, 0));
        }
        else if (file.Sheets is [var sheet] && sheet.Name == LEDGER && sheet.At(1, sheet.Columns) == RECORD)
        {
            records = Enumerable.Range(FIRST_DATA_ROW, sheet.Rows - 1)
                .Select(row => sheet.At(row, sheet.Columns));
        }
        else if (file.HasText)
        {
            records = file.Content.ReplaceLineEndings(LF).Split(LF);
        }
        else
        {
            throw new InvalidDataException(file.Name);
        }
        if (records.Count(row => row == expected) != 1)
        {
            throw new InvalidDataException($"Missing or duplicate reference record in {file.Name}.");
        }
    }

    private static void CheckArithmetic(Case sample)
    {
        if (sample.Operation is not { } operation)
        {
            return;
        }
        var (left, right) = sample.Inputs();
        var first = Calculation.Evaluate(operation, left, right);
        var final = first;
        List<string> equations = [first.Equation];
        if (sample.FinalOperation is { } next)
        {
            final = Calculation.Evaluate(next, first.Value, right);
            equations.Add(final.Equation);
            if (sample.Verified([final.Equation]) || sample.Verified(equations.AsEnumerable().Reverse()))
            {
                throw new InvalidDataException("The scorer accepted a missing or reversed operation.");
            }
        }
        if (sample.Expected != final.Value.ToString(CultureInfo.InvariantCulture)
            || !sample.Verified(equations) || sample.Verified([]))
        {
            throw new InvalidDataException(sample.Id);
        }
    }

    private const int FIRST_DATA_ROW = 2;
    private const string LF = "\n";
    private const string LEDGER = "Ledger";
    private const string RECORD = "Record";
    private const string MANIFEST = "round.json";
    private const int CASE_COUNT = 12;
    internal const int CEILING = 360;
    internal static readonly Case[] Cases =
    [
        Case.Fixture("beacon",
            "Does the approved dawn beacon code match the active dawn transmitter code? Give yes or no.",
            "approval.pdf", "radio.pdf", "yes",
            "P9 | dawn | approved | Plum", "R6 | dawn | active | Plum"),
        Case.Fixture("canal",
            "Which vessel has active lock clearance and a confirmed noon berth? Give its name.",
            "clearance.pdf", "berths.pdf", "Aster",
            "L5 | lock | active | Aster", "B9 | noon | confirmed | Aster"),
        Case.Fixture("harvest",
            "How many grade A pears were packed across both sites? Give an integer.",
            "orchard.xlsx", "terrace.xlsx", "422",
            "O3 | pears A | packed | 169", "T1 | pears A | packed | 253",
            ArithmeticOperation.Add),
        Case.Fixture("returns",
            "Compute the net number of accepted monitors after deducting monitors with confirmed " +
            "returns. Give an integer.",
            "intake.xlsx", "claims.xlsx", "183",
            "I6 | monitor | accepted | 210", "C4 | monitor | confirmed | 27",
            ArithmeticOperation.Subtract),
        Case.Fixture("relay",
            "Which runner has a valid relay licence and a confirmed reserve place? Give the runner " +
            "name.",
            "licenses.txt", "roster.xlsx", "Uma",
            "A3 | relay | valid | Uma", "R4 | reserve | confirmed | Uma"),
        Case.Fixture("freight",
            "Does the cold freight destination on the active manifest match the cold freight " +
            "destination on the final receipt? Give yes or no.",
            "manifest.pdf", "receipt.txt", "no",
            "M4 | cold | active | Dover", "D7 | cold | final | York"),
        Case.Fixture("trays",
            "Add the loose red tiles to one full tray of red tiles, then divide the sum by the red tray " +
            "capacity. Use the calculator for both operations. Give an integer.",
            "loose.xlsx", "tray.txt", "7",
            "K3 | red | loose | 108", "F9 | red | capacity | 18",
            ArithmeticOperation.Add) with { FinalOperation = ArithmeticOperation.Divide },
        Case.Fixture("spools",
            "Reserve one standard spool from the available copper wire length. Subtract its length, " +
            "then divide the remainder by the same spool length. Use the calculator for both " +
            "operations. Give an integer.",
            "wire.txt", "spec.pdf", "16",
            "H3 | copper | available | 425", "S8 | copper | standard | 25",
            ArithmeticOperation.Subtract) with { FinalOperation = ArithmeticOperation.Divide },
        Case.Fixture("gate",
            "Two equally binding rules specify the only allowed visitor entrance. Give its colour if " +
            "they agree or ambiguous if they conflict.",
            "venue.txt", "event.txt", "ambiguous",
            "V2 | visitor | only | green", "E6 | visitor | only | blue"),
        Case.Fixture("tuning",
            "Two equally authoritative manuals give a mandatory setting for chamber C. Give the setting " +
            "if they agree or ambiguous if they conflict.",
            "manual.pdf", "addendum.xlsx", "ambiguous",
            "J8 | chamber C | mandatory | soft", "G9 | chamber C | mandatory | firm"),
        Case.Fixture("paint",
            "What is the combined volume of delivered white paint in litres? Give the number or unknown " +
            "if a required quantity is missing.",
            "supplier.xlsx", "depot.txt", "unknown",
            "Y4 | white | delivered | 88", "X5 | white | delivered | not recorded"),
        Case.Fixture("shuttle",
            "Is the confirmed arrival terminal the same as the booked departure terminal for shuttle N? " +
            "Give yes, no or unknown if a terminal is unavailable.",
            "arrival.pdf", "booking.xlsx", "unknown",
            "A8 | shuttle N | confirmed | pending", "B5 | shuttle N | booked | North")
    ];
}
