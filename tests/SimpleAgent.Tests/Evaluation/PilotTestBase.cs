using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;
using PilotCase = AutonomousPilot.Case;

namespace SimpleAgent.Tests;

public abstract class PilotTestBase : IDisposable
{
    private protected static async Task<Dictionary<string, object>> ReleaseReadsAsync(string[] paths)
    {
        var reads = new Dictionary<string, object>();
        foreach (var path in paths)
        {
            var file = await AgentHost.LoadAttachmentAsync(path, default);
            reads[file.Name] = file.Sheets is [var sheet]
                ? Call("read", "table_read",
                    JsonSerializer.Serialize(new { sheet = sheet.Name, range = $"A1:E{sheet.Rows}" }))
                : Read("read", file.Name, pdfPage: file.Pdf?.CurrentSignedPage ?? 1);
        }
        return reads;
    }

    private protected static string? BoundFile(JsonElement request)
    {
        var input = request.GetProperty("input");
        string text = (input.ValueKind == JsonValueKind.String ? input : input[0].GetProperty("content"))
            .GetString()!;
        using var context = JsonDocument.Parse(text.Split('\n')[^1]);
        return context.RootElement.GetProperty("boundDocument").GetString();
    }

    private protected static string? Operation(PilotCase sample) => sample.Id switch
    {
        "stock" or "registry" or "dispatch" => "add",
        "margin" or "balance" or "refund" => "subtract",
        "invoice" or "packing" => "multiply",
        "allocation" or "stipend" => "divide",
        _ => null
    };

    private protected static string[] RecordReads(PilotCase sample, int firstPage, int secondPage)
    {
        var east = Read("east", sample.EastName, "file2", secondPage);
        if (!sample.WestName.EndsWith(".xlsx", StringComparison.Ordinal))
        {
            return [Complete("read", Read("west", sample.WestName, "file1", firstPage), east)];
        }
        return
        [
            Complete("switch", Call("select", "select_attachment", """{"number":2}""")),
            Complete("read", Call("list", "table_list", """{"document":"file1"}"""), east),
            Complete("cells", Call("west", "table_read",
                """{"document":"file1","sheet":"Ledger","range":"A1:E4","bottom_right":false}"""))
        ];
    }

    private protected static object Read(string id, string file, string? document = null, int pdfPage = 2) =>
        Path.GetExtension(file) switch
        {
            ".pdf" => Call(id, "pdf_read_page", document is null
                ? JsonSerializer.Serialize(new { page = pdfPage, offset = 0 })
                : JsonSerializer.Serialize(new { document, page = pdfPage, offset = 0 })),
            ".xlsx" => Call(id, "table_read", document is null ? """{"sheet":"Ledger","range":"A1:E5"}""" :
                JsonSerializer.Serialize(new { document, sheet = "Ledger", range = "A1:E5" })),
            _ => Call(id, "read_file", document is null ? "{}" :
                JsonSerializer.Serialize(new { document, expected_text = (string?)null }))
        };

    private protected static string Reply(PilotCase sample, string mode, JsonElement request, bool duplicate = false,
        bool facts = false, bool literal = false, string? invoiceOperand = null, string? calculationSource = null,
        (string West, string East)? supplier = null, int pdfPage = 2, string? literalTotal = null,
        string? plannedOperation = null)
    {
        if (!request.TryGetProperty("stream", out var stream) || !stream.GetBoolean())
        {
            string lookup = sample.Id == "refund" ? "Read Maya" : "Read";
            List<object> steps =
            [
                new { kind = "read", file = sample.WestName, instruction = lookup, parallel = false },
                new { kind = "read", file = sample.EastName, instruction = lookup, parallel = mode == "parallel" }
            ];
            if (facts && (plannedOperation ?? Operation(sample)) is { } operation)
            {
                steps.Add(new { kind = "calculate", operation, left = invoiceOperand ?? "F1.1", right = "F2.1" });
            }
            steps.Add(new { kind = "answer", instruction = "Compare" });
            var plan = JsonNode.Parse(WorkFixture.PLAN)!;
            plan["output"]![0]!["content"]![0]!["text"] = JsonSerializer.Serialize(new { steps });
            return plan.ToJsonString();
        }

        string? previous = request.TryGetProperty("previous_response_id", out var id) ? id.GetString() : null;
        if (previous is null)
        {
            if (mode == "single")
            {
                if (PilotCase.Holdout.Contains(sample) || PilotCase.Structured.Contains(sample)
                    || PilotCase.Mixed.Contains(sample))
                {
                    return Complete("pair", Read("a", sample.WestName, "file1"), Read("b", sample.EastName, "file2"));
                }
                return Complete("first", Read("a", sample.WestName),
                    Call("switch", "select_attachment", """{"number":2}"""));
            }
            var input = request.GetProperty("input");
            string text = (input.ValueKind == JsonValueKind.String ? input : input[0].GetProperty("content"))
                .GetString()!;
            using var context = JsonDocument.Parse(text.Split('\n')[^1]);
            if (context.RootElement.GetProperty("boundDocument").GetString() is { } file)
            {
                return Complete(file, Read("read", file, pdfPage: pdfPage));
            }
        }
        if (previous == "first")
        {
            return Complete("second", Read("b", sample.EastName));
        }
        if (previous == sample.WestName || previous == sample.EastName)
        {
            string line = previous == sample.WestName ? sample.WestLine : sample.EastLine;
            Assert.Contains(line, request.GetProperty("input")[0].GetProperty("output").GetString());
            if (supplier.HasValue)
            {
                string other = previous == sample.WestName
                    ? "Dew | Opal | passed | current" : "express | active | Coral | Wood";
                return Complete("row", Message(JsonSerializer.Serialize(new { facts = new[] { other, line } })));
            }
            string[] rows = invoiceOperand is null ? [line]
                : (previous == sample.WestName ? sample.West : sample.East).Split('\n');
            return facts ? Complete("row", Message(JsonSerializer.Serialize(new { facts = rows })))
                : Submit(line, [(line, "read_file", line)], false);
        }
        if (supplier is { } refs)
        {
            return Submit($"Result: Indigo\n{sample.WestLine}\n{sample.EastLine}",
                [("Indigo", refs.West, sample.WestLine), ("Indigo", refs.East, sample.EastLine)], true);
        }
        if (invoiceOperand is not null || calculationSource is not null)
        {
            string total = invoiceOperand == "F1.1" ? "56" : sample.Expected;
            return Submit($"Result: {total}\n{sample.WestLine}\n{sample.EastLine}",
                [(sample.WestLine, "S1.1", sample.WestLine), (sample.EastLine, "S2.1", sample.EastLine),
                    (total, calculationSource ?? "S3.1", total)], true);
        }
        if (literalTotal is not null)
        {
            string template = $"Result: {literalTotal}\n{sample.WestLine}\n{sample.EastLine}";
            return Complete("report", Message(JsonSerializer.Serialize(new { template, fulfilled = true })));
        }
        if (literal)
        {
            const string template = "Result: Lark\nReed | night approved | Lark\nQuartz | cold insured | Lark";
            return Complete("report", Message(JsonSerializer.Serialize(new { template, fulfilled = true })));
        }
        if (facts)
        {
            if (Operation(sample) is null)
            {
                return Complete("report", Message(JsonSerializer.Serialize(new
                {
                    decision = "Result: " + sample.Expected,
                    support = new[] { "F1.1", "F2.1" },
                    fulfilled = true
                })));
            }
            const string value = "{F3.1}";
            string template = "Result: " + value + "\n{F1.1}\n{F2.1}";
            return Complete("report", Message(JsonSerializer.Serialize(new { template, fulfilled = true })));
        }
        string? calculation = sample.Id switch
        {
            "dispatch" => """{"operation":"add","left":74,"right":63}""",
            "refund" => """{"operation":"subtract","left":864,"right":329}""",
            "packing" => """{"operation":"multiply","left":38,"right":17}""",
            "stipend" => """{"operation":"divide","left":936,"right":12}""",
            "balance" => """{"operation":"subtract","left":830,"right":265}""",
            "registry" => """{"operation":"add","left":76,"right":58}""",
            "stock" => """{"operation":"add","left":47,"right":68}""",
            "invoice" => """{"operation":"multiply","left":27,"right":14}""",
            "allocation" => """{"operation":"divide","left":315,"right":9}""",
            "margin" => """{"operation":"subtract","left":203,"right":127}""",
            _ => null
        };
        if (calculation is not null && previous != "calculated")
        {
            return Complete("calculated", Call("compute", "calculator", calculation));
        }
        string answer = $"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}";
        if (mode == "single")
        {
            return Complete("final", Message(answer));
        }
        List<(string, string, string)> claims =
            [(sample.WestLine, "S1.1", sample.WestLine), (sample.EastLine, "S2.1", sample.EastLine)];
        if (duplicate)
        {
            claims[1] = claims[0];
            answer = answer.Replace(sample.EastLine, sample.WestLine);
        }
        if (calculation is not null)
        {
            claims.Add((sample.Expected, "calculator", sample.Expected));
        }
        return Submit(answer, claims, true);
    }

    private protected static string Submit(string answer,
        List<(string Claim, string Source, string Quote)> rows, bool final) =>
        Complete("done", Message(JsonSerializer.Serialize(new
        {
            answer,
            stepComplete = true,
            fulfilled = final,
            claims = rows.Select(r => new { claim = r.Claim, source = r.Source, quote = r.Quote }),
            conflicts = Array.Empty<string>(),
            assumptions = Array.Empty<string>(),
            questions = Array.Empty<string>()
        })));

    public void Dispose() => _directory.Delete(true);

    private protected readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
}
