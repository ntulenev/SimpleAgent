using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Tables;
using SimpleAgent.Hosting;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class WorkConstraintTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClippedTableRetainsOnlyCompleteCells(bool addressed)
    {
        var task = TaskFor("Read") with { Steps = ["[file:a.txt] Read", "Report"] };
        const string first = "approved \"€\"";
        var sheet = new TableSheet("Status", [[first, new string('x', 1030)]]);
        string json = addressed ? """{"sheet":"Status","range":"A1:B1","document":"local"}"""
            : """{"sheet":"Status","range":"A1:B1"}""";
        var call = new SimpleAgent.Models.Turns.FunctionCall(new("call"), ToolNames.TABLE_READ, json);
        using var args = JsonDocument.Parse(json);
        var receipt = Tools.TableFunctions.Execute(call, args.RootElement, Attachment.FromSheets("a.txt", [sheet]))
            .WithDocument("a.txt", "Status");
        var source = Assert.Single(WorkEvidence.ObserveSources(task, [receipt], [], 1));
        Assert.True(source.Truncated);
        Assert.Equal(first, Assert.Single(source.Cells));
        var entry = new WorkEvidence { Step = 1, Sources = [source] };
        var snapshot = task with { Results = [first], Evidence = [entry], State = WorkState.Paused };
        WorkInvariants.Validate(snapshot);
        Assert.Throws<InvalidDataException>(() => WorkInvariants.Validate(snapshot with
        {
            Evidence = [entry with { Sources = [source with { Cells = ["denied"] }] }]
        }));
    }

    [Theory]
    [InlineData("table_read", "not approved")]
    [InlineData("pdf_read_page", "offset=0 end of page\nnot approved")]
    public void OneSourceCannotReverseTheMeaningOfARecord(string tool, string excerpt)
    {
        var source = new WorkSource("S1.1", tool, "a.txt", excerpt, "", true) { Cells = ["not approved"] };
        var evidence = new WorkEvidence { Step = 1, Sources = [source], Structured = true, Fulfilled = true };
        Assert.Empty(WorkFactCodec.Extract("""{"facts":["approved"]}""", evidence, "a.txt", out _));
        Assert.Single(WorkFactCodec.Extract("""{"facts":["not approved"]}""", evidence, "a.txt", out _));
        var item = TaskFor("Read") with { Steps = ["[file:a.txt] Read", "Report"] };
        var draft = new WorkDraft("approved", evidence with
        {
            Claims = [new WorkClaim("approved", "approved", source.Id)]
        }, "");
        Assert.NotEqual(WorkValidation.ACCEPT, WorkValidation.Check(item, draft));
        Assert.Throws<InvalidDataException>(() => WorkSnapshotCodec.Encode(item with { PendingDraft = draft }));
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("Sources disagree on the current value")]
    public async Task WordingCannotChangeTheConflictRouteAsync(string message)
    {
        var finding = new WorkFinding(message, WorkFindingKind.Conflict);
        var decision = await Logic.TaskWorkflows.RouteAsync(() => finding, _ => true, default);
        Assert.Equal(WorkAction.Replan, decision.Action);
        Assert.Equal(message, decision.Reason);
    }

    [Fact]
    public void TerminalCompletionWinsOverLateFailureOrPause()
    {
        var completed = TaskFor("Report") with { Steps = ["Report"], Results = ["done"], State = WorkState.Completed };
        foreach (var state in new[] { WorkState.Failed, WorkState.Paused, WorkState.Running })
        {
            var late = completed with { State = state, Results = [] };
            Assert.Same(completed, WorkTransitions.Commit(completed, late, true, null, TimeSpan.Zero));
        }
    }

    [Fact]
    public void SavedFormulaPreservesScalarOperandsAndRejectsSourceIds()
    {
        const string json = """{"Operation":0,"Left":"F1.1","Right":"F2.1"}""";
        var formula = Assert.IsType<WorkFormula>(JsonSerializer.Deserialize<WorkFormula>(json));
        Assert.Equal(SimpleAgent.Models.Tasks.FactId.Create(1, 1), formula.Left);
        Assert.Equal(json, JsonSerializer.Serialize(formula));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<WorkFormula>(json.Replace("F1.1", "S1.1")));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<WorkFormula>(json.Replace("\"F2.1\"", "null")));
        Assert.Throws<ArgumentException>(() => new WorkOperand("key", "S1.1"));
    }

    [Fact]
    public void SavedFactRetainsWireFormatAndTypedProvenance()
    {
        const string json = """{"Id":"F1.2","SourceId":"S1.12","Quote":"row"}""";
        var fact = Assert.IsType<WorkFact>(JsonSerializer.Deserialize<WorkFact>(json));
        Assert.Equal(SimpleAgent.Models.Tasks.FactId.Create(1, 2), fact.Key);
        Assert.Equal(SimpleAgent.Models.Tasks.SourceId.Create(1, 12), fact.SourceKey);
        Assert.Equal(json, JsonSerializer.Serialize(fact));
        Assert.Throws<ArgumentException>(() => fact with { SourceId = fact.Id });
    }

    [Theory]
    [InlineData("S1.1", "F1.1")]
    [InlineData("F1.1", "F1.2")]
    [InlineData("F0.1", "S1.1")]
    [InlineData("F1.1", "S1.01")]
    public void InvalidEvidenceReferencesAreRejected(string id, string source)
    {
        string json = JsonSerializer.Serialize(new { Id = id, SourceId = source, Quote = "row" });
        Assert.Throws<ArgumentException>(() => JsonSerializer.Deserialize<WorkFact>(json));
    }

    [Theory]
    [InlineData("F1 | coats | shipped | 18", true)]
    [InlineData("F2 | coats | reserved | 18", false)]
    [InlineData("F3 | shirts | shipped | 18", false)]
    public void DirectAndCheckedSelectionAgree(string quote, bool accepted)
    {
        const string goal = "How many coats shipped? Give an integer or unknown.";
        string[] rows = ["F1 | coats | shipped | 18", "F2 | coats | reserved | 18", "F3 | shirts | shipped | 18"];
        var source = new WorkSource("S1.1", "read_file", "a.txt", string.Join("\n", rows), "", true);
        Assert.Equal(accepted, WorkRecord.Eligible(WorkConstraints.ReadQuestion(goal), source, quote));
        Assert.Equal(accepted, RecordSelection.Eligible(CodedRecord.Parse(quote)!,
            rows.Select(row => CodedRecord.Parse(row)!), RecordSelection.Words(goal), true));
    }

    [Fact]
    public void DivisionRequiresTheObservedDifferenceAndSameDivisor()
    {
        const string goal = "Subtract crates and divide the remainder by the same number.";
        var difference = Calculation.Evaluate(ArithmeticOperation.Subtract, 12, 4);
        var division = Calculation.Evaluate(ArithmeticOperation.Divide, 8, 4);
        bool Valid(params Calculation[] calls) => RecordSelection.VerifiedDivision(goal,
            RecordSelection.Dividend(goal)!.Value, calls, 12, 4, calls.Last().Value);
        Assert.True(Valid(difference, division));
        Assert.False(Valid(division));
        Assert.False(Valid(difference, Calculation.Evaluate(ArithmeticOperation.Divide, 8, 12)));
        Assert.False(Valid(Calculation.Evaluate(ArithmeticOperation.Add, 4, 4), division));
    }

    [Theory]
    [InlineData("Which candidate has valid training and a current permit? Give the name.", "Name", false)]
    [InlineData("Does the booked city match the final city? Give yes or no.", "Equality", false)]
    [InlineData("Does Pat qualify? Give yes or no.", "General", false)]
    [InlineData("What is the total? Give an integer or unknown.", "Integer", true)]
    public void ReadsOnlyExplicitAnswerConstraints(string question, string expected, bool unknown)
    {
        var item = TaskFor(question);
        var constraints = WorkConstraints.Read(item)!;
        Assert.Equal(expected, constraints.Result.ToString());
        Assert.Equal(unknown, constraints.AllowUnknown);
        Assert.Null(WorkConstraints.Read(item with { Validate = false }));
        Assert.Null(WorkConstraints.Read(item with { Web = true }));
        Assert.Null(WorkConstraints.Read(item with { ConnectorId = "remote" }));
    }

    [Fact]
    public void KeepsUnrelatedTermsOutOfBoundRequests()
    {
        var item = TaskFor("Which student has a valid licence and a private-award? Give the name.\nprivate-notes");
        string request = WorkFactCodec.Question(item, "[file:a.txt] Read valid licence rows", "a.txt");
        Assert.Contains("\"Terms\":[\"valid\",\"licence\"]", request);
        Assert.DoesNotContain("private", request);
    }

    [Theory]
    [InlineData("Read confirmed returns", false)]
    [InlineData("Read confirmed monitor returns", true)]
    [InlineData("Read confirmed monitors", true)]
    public void PreservesRepeatedProductsAcrossReads(string instruction, bool valid)
    {
        var item = TaskFor("Count accepted monitors after deducting monitors with confirmed returns.");
        string plan = JsonSerializer.Serialize(new
        {
            steps = new[] { "[file:a.txt] Read accepted monitors", "[file:b.txt] " + instruction,
                "[calc:subtract F1.1 F2.1]", "Report" }
        });
        if (valid)
        {
            Assert.Equal(4, WorkPlanner.Parse(item, plan).Length);
            return;
        }
        var error = Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, plan));
        Assert.Equal(new WorkPlanIssue("read_subject", 2), WorkPlanCodec.Issue(error));
    }

    [Fact]
    public void PreservesTheExplicitlyRepeatedDivisor()
    {
        var item = TaskFor("Subtract one unit, then divide the remainder by the same unit size.");
        const string plan = """
            {"steps":["[file:a.txt] Read","[file:b.txt] Read","[calc:subtract F1.1 F2.1]",
            "[calc:divide F3.1 F1.1]","Report"]}
            """;
        var error = Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, plan));
        Assert.Equal(new WorkPlanIssue("formula_divisor", 4), WorkPlanCodec.Issue(error));
        Assert.Equal(5, WorkPlanner.Parse(item, plan.Replace("F3.1 F1", "F3.1 F2")).Length);
    }

    [Fact]
    public void RequiresTheIntermediateDividendWhenExplicit()
    {
        var item = TaskFor("Subtract one unit, then divide the remainder by the unit size.");
        const string plan = """
            {"steps":["[file:a.txt] Read","[file:b.txt] Read","[calc:subtract F1.1 F2.1]",
            "[calc:divide F1.1 F2.1]","Report"]}
            """;
        var error = Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, plan));
        Assert.Equal(new WorkPlanIssue("formula_dividend", 4), WorkPlanCodec.Issue(error));
        Assert.Equal(5, WorkPlanner.Parse(item, plan.Replace("divide F1", "divide F3")).Length);
    }

    [Theory]
    [InlineData("Count accepted monitors after deducting monitors with confirmed returns. Give an integer.",
        "C3 | keyboard | confirmed | 14", "C4 | monitor | confirmed | 27")]
    [InlineData("Read the available copper and the standard spool. Give an integer.",
        "S7 | copper | compact | 20", "S8 | copper | standard | 25")]
    [InlineData("How many grade A pears were packed? Give an integer.",
        "A2 | pears B | packed | 15", "A3 | pears A | packed | 20")]
    public void ChecksTheActualOperandAgainstOtherObservedRecords(string question, string wrong, string correct)
    {
        var source = new WorkSource("S1.1", "read_file", "a.txt", $"{wrong}\n{correct}", "", true);
        var item = TaskFor(question) with
        {
            Evidence = [new WorkEvidence
            {
                Step = 1, Sources = [source], Facts = [new("F1.1", source.Id, wrong), new("F1.2", source.Id, correct)]
            }]
        };
        var calculation = new WorkFormula(SimpleAgent.Models.Tools.ArithmeticOperation.Add, new("F1.1"), new("F2.1"));
        Assert.False(calculation.MatchesMeasures(item));
        Assert.True((calculation with { Left = new("F1.2") }).MatchesMeasures(item));
    }

    [Theory]
    [InlineData("pending", "no", false)]
    [InlineData("pending", "unknown", true)]
    [InlineData("North", "unknown", false)]
    [InlineData("South", "no", true)]
    [InlineData("South", "ambiguous", false)]
    public void DistinguishesAbsentFromUnequalValues(string left, string answer, bool valid)
    {
        var item = TaskFor("Does the booked gate match the final gate? Give yes, no or unknown if unavailable.");
        Assert.Equal(valid, WorkRecord.Supports(WorkConstraints.Read(item)!, answer,
            [$"A1 | gate | booked | {left}", "B2 | gate | final | North"]));
    }

    [Theory]
    [InlineData("gate", "blue", "ambiguous", true)]
    [InlineData("gate", "green", "ambiguous", false)]
    [InlineData("gate", "green", "green", true)]
    [InlineData("exit", "blue", "ambiguous", false)]
    [InlineData("gate", "pending", "ambiguous", false)]
    public void RequiresConflictingValuesForTheSameField(string field, string right, string answer, bool valid)
    {
        var item = TaskFor("Give the gate colour or ambiguous if the rules conflict.");
        Assert.Equal(valid, WorkRecord.Supports(WorkConstraints.Read(item)!, answer,
            ["A1 | gate | mandatory | green", $"B2 | {field} | mandatory | {right}"]));
    }

    [Theory]
    [InlineData("not recorded", true)]
    [InlineData("0", false)]
    [InlineData("pending review", false)]
    public void RequiresEvidenceWhenUnknownReplacesAnInteger(string field, bool expected)
    {
        const string goal = "Give an integer or unknown. Use three lines. Result: <answer>";
        const string first = "A1 | green | received | 32";
        string second = $"B1 | green | received | {field}";
        string answer = $"Result: unknown\n{first}\n{second}";
        Assert.Equal(expected, SimpleAgent.Models.Tools.RequestedResult.Supported(goal, answer, [first, second]));
    }

    [Theory]
    [InlineData(2, 1, "review")]
    [InlineData(3, 0, "review")]
    [InlineData(3, 1, "repair")]
    public async Task ReservesBudgetForACorrectedReadAndReportAsync(int remaining, int tools, string expected)
    {
        var item = TaskFor("Which runner has a valid licence? Give the name.") with
        {
            Steps = ["[file:a.txt] Read valid licence", "Report"],
            State = WorkState.Running,
            Limits = new WorkOptions { MaxRequests = 10, MaxTools = 5 },
            Requests = 10 - remaining,
            Tools = 5 - tools
        };
        var evidence = new WorkEvidence
        {
            Step = 1,
            Sources = [new WorkSource("S1.1", "read_file", "a.txt",
                "A2 | licence | expired | Ava\nA3 | licence | valid | Yasmin", "", true)]
        };
        var draft = new WorkDraft("malformed", evidence, string.Empty);
        var decision = await WorkValidation.RouteAsync(item, draft, default);
        Assert.Equal(expected == "repair" ? WorkAction.Repair : WorkAction.Review, decision.Action);
        Assert.Equal(WorkValidation.Check(item, draft), decision.Reason);
        var repeated = await WorkValidation.RouteAsync(item with { PendingDraft = draft }, draft, default);
        Assert.Equal(WorkAction.Review, repeated.Action);
        var rejected = WorkTransitions.Reject(item, draft, decision);
        Assert.Equal(decision.Reason, rejected.Error);
        var issue = rejected.PendingDraft!.Issue;
        Assert.Equal(new WorkRepair("invalid_rows", null, "licence", "valid"), issue);
        var retry = item with { PendingDraft = draft with { Issue = issue } };
        var operand = Models.Tasks.FactId.Create(1, 1);
        var finding = new WorkFinding("Updated wording", WorkFindingKind.InvalidOperand, operand);
        Assert.Equal(operand.Value, WorkReadRepair.Describe(item, evidence, finding)?.Reference);
        Assert.Equal(issue, WorkReadRepair.Issue(retry with
        {
            PendingDraft = retry.PendingDraft! with { Reason = "Earlier wording" }
        }, "a.txt"));
        Assert.Null(WorkReadRepair.Issue(retry, "b.txt"));
        Assert.Equal(issue, WorkReadRepair.Issue(retry, "a.txt"));
        Assert.Null(WorkReadRepair.Filters(retry, "b.txt"));
        Assert.Equal(new WorkRecordFilter("licence", "valid"), WorkReadRepair.Filters(retry, "a.txt"));
        Assert.Null(WorkReadRepair.Filters(retry with { Goal = "Read valid and expired licence rows" }, "a.txt"));
    }

    [Fact]
    public void RecoversOnlyEligibleLocalRowsAndKeepsQuestionsAndConflicts()
    {
        const string first = "A1 | runner | valid | Luke";
        const string second = "A2 | runner | valid | Ines";
        var item = TaskFor("Which valid runner won? Give the name.") with
        {
            Steps = ["[file:a.txt] Read", "[file:b.txt] Read", "Report"]
        };
        var source = new WorkSource("S1.1", "read_file", "a.txt", first + "\n" + second, "", true);
        var entry = new WorkEvidence { Step = 1, Sources = [source] };
        var recovered = WorkReadRepair.Recover(item, entry);
        Assert.Equal([first, second], recovered!.Value.Select(f => f.Quote));
        var selection = entry with { Facts = [new WorkFact("F1.1", "S1.1", second)] };
        var expanded = WorkReadRepair.Recover(item, selection)!.Value;
        Assert.Equal(selection.Facts[0], expanded[0]);
        Assert.Equal(new WorkFact("F1.2", "S1.1", first), expanded[1]);
        Assert.Null(WorkReadRepair.Recover(item with { FixedOperands = true }, entry));
        Assert.Null(WorkReadRepair.Recover(item with { Web = true }, entry));
        Assert.Null(WorkReadRepair.Recover(item, entry with { Questions = ["Which runner?"] }));
        Assert.Null(WorkReadRepair.Recover(item, entry with { Conflicts = ["Conflict"] }));
        Assert.Null(WorkReadRepair.Recover(item, entry with { Sources = [source with { Truncated = true }] }));
        Assert.Null(WorkReadRepair.Recover(item, entry with { Sources = [source, source] }));
        Assert.Null(WorkReadRepair.Recover(item with { Goal = "Does the valid runner match? Give yes or no." }, entry));
        const string conflict = """{"facts":["a"],"question":"","conflict":"blocked","needsLookup":false}""";
        Assert.Empty(WorkFactCodec.Extract(conflict, entry, "a.txt", out _, out bool possible));
        Assert.False(possible);
        const string duplicate = """{"facts":["runner","runner"]}""";
        Assert.Empty(WorkFactCodec.Extract(duplicate, entry, "a.txt", out _, out possible));
        Assert.True(possible);
    }

    [Fact]
    public void TypedRowsSurviveReloadWithoutDependingOnFactOrder()
    {
        const string first = "K1 | green | received | 13";
        const string second = "K2 | red | received | 19";
        var entry = new WorkEvidence
        {
            Step = 1,
            Facts = [new WorkFact("F1.1", "S1.1", second)],
            Sources = [new("S1.1", "read_file", "a.txt", first + "\n" + second, "", true)]
        };
        var task = TaskFor("Read red received rows.") with
        {
            Steps = ["[file:a.txt] Read", "Report"],
            Evidence = [entry]
        };
        var loaded = JsonSerializer.Deserialize<WorkItem>(JsonSerializer.Serialize(task))!;
        var rows = WorkRow.Read(loaded, loaded.Evidence[0]).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Null(rows[0].Fact);
        var chosen = Assert.Single(rows, row => row.Matches(WorkConstraints.Read(task)!));
        Assert.Equal("19", chosen.Row.Value);
        Assert.Equal("F1.1", chosen.Fact!.Id);
        Assert.Equal(second, chosen.Quote);
        var reordered = entry with { Facts = [new("F1.1", "S1.1", first), new("F1.2", "S1.1", second)] };
        Assert.Equal(chosen.Key, WorkRow.Read(task, reordered).Last().Key);
        Assert.NotEqual(rows[0].Key, chosen.Key);
        var changed = task with { Files = [new("a.txt", "new")] };
        Assert.NotEqual(chosen.Key, WorkRow.Read(changed, entry).Last().Key);
        var partial = entry with { Sources = [entry.Sources[0] with { Truncated = true }] };
        Assert.Equal(first, Assert.Single(WorkRow.Read(task, partial)).Quote);
        var wrong = entry with { Sources = [entry.Sources[0] with { Documents = ["b.txt"] }] };
        Assert.Empty(WorkRow.Read(task, wrong));
    }

    [Theory]
    [InlineData("clay", "stone", "yes", "no")]
    [InlineData("8.50", "8.5", "no", "yes")]
    [InlineData("007", "7", "yes", "no")]
    public void ComparesVerifiedFieldsInsteadOfJustCheckingTheAnswerType(string first, string second,
        string proposed, string correct)
    {
        const string goal = "Does the installed lining match the specified lining? Give yes or no.\n" +
            "Give three plain lines: Result: <answer>";
        string[] rows = [$"W2 | section D | installed | {first}", $"V7 | section D | specified | {second}"];
        string answer = $"Result: {proposed}\n{rows[0]}\n{rows[1]}";
        string expected = $"Result: {correct}\n{rows[0]}\n{rows[1]}";
        Assert.False(SimpleAgent.Models.Tools.RequestedResult.Supported(goal, answer, rows));
        Assert.Equal(expected, SimpleAgent.Models.Tools.RequestedResult.CorrectComparison(goal, answer, rows));
        Assert.Equal(answer, SimpleAgent.Models.Tools.RequestedResult.CorrectComparison(goal, answer,
            rows.Reverse().ToArray()));
        Assert.Equal(answer, SimpleAgent.Models.Tools.RequestedResult.CorrectComparison("Do not " + goal,
            answer, rows));
    }

    [Theory]
    [InlineData("Who won? Give the name.", "pilot", "Yasmin", "pilot", false)]
    [InlineData("Give the colour or ambiguous.", "red", "red", "ambiguous", false)]
    [InlineData("Give the colour or ambiguous.", "red", "blue", "ambiguous", true)]
    [InlineData("Does the value match? Give yes, no or unknown.", "pending", "blue", "no", false)]
    public void ChecksTheMeaningOfCodedDecisions(string prompt, string first, string second, string value, bool valid)
    {
        string[] rows = [$"W1 | pilot | signed | {first}", $"E1 | pilot | signed | {second}"];
        Assert.Equal(valid, SimpleAgent.Models.Tools.RequestedResult.Supported(prompt + "\nResult: <answer>",
            "Result: " + value, rows));
    }

    [Theory]
    [InlineData("add", "Add one carton, then divide the sum by the carton size.")]
    [InlineData("subtract", "Subtract a coil, then divide the remainder by the same coil size.")]
    public void CompilesTheIntermediateFromTheOperationOrder(string operation, string goal)
    {
        var item = TaskFor(goal + " Give an integer.");
        string plan = $$"""
            {"steps":[{"kind":"read","file":"a.txt","instruction":"Read","parallel":false},
            {"kind":"read","file":"b.txt","instruction":"Read","parallel":false},
            {"kind":"calculate","operation":"{{operation}}","left":"F1.2","right":"F2.1"},
            {"kind":"calculate","operation":"divide","left":"F1.1","right":"F2.1"},
            {"kind":"answer","instruction":"Report"}]}
            """;
        var compiled = WorkPlanner.Parse(item, plan);
        Assert.Equal($"[calc:{operation} F1.2 F2.1]", compiled[2]);
        Assert.Equal("[calc:divide F3.1 F2.1]", compiled[3]);
        Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item with { FixedOperands = true }, plan));
        Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, plan.Replace("F1.2", "F5.1")));
        Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, plan.Replace(operation, "multiply")));
    }

    [Fact]
    public void CompilesNamedInputsToTheActualReadOrder()
    {
        var item = TaskFor("Add one pack, then divide the sum by the pack size. Give an integer.");
        const string plan = """
            {"steps":[{"kind":"read","file":"b.txt","instruction":"Read","parallel":false},
            {"kind":"read","file":"a.txt","instruction":"Read","parallel":false},
            {"kind":"expression","operation":"divide","left":{"operation":"add","left":"a.txt","right":"b.txt"},
            "right":"b.txt"},{"kind":"answer","instruction":"Report"}]}
            """;
        var compiled = WorkPlanner.Parse(item, plan);
        Assert.Equal("[calc:add F2.1 F1.1]", compiled[2]);
        Assert.Equal("[calc:divide F3.1 F1.1]", compiled[3]);
        Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, plan.Replace("a.txt", "foreign.txt")));
        Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, plan.Replace("add", "multiply")));
    }

    [Fact]
    public void DiscoversOnlyRelevantFieldsAndKeepsRecordValuesOutOfPlanning()
    {
        var item = TaskFor("Does the programmed signal for tower B match its required signal? Give yes or no.") with
        {
            Files = [new("settings.xlsx", "a"), new("code.txt", "b")]
        };
        var book = Attachment.FromSheets("settings.xlsx", [new TableSheet("Ledger",
        [
            ["Name", "Value", "Record", "Hidden data"],
            ["Confidential", "265", "G4 | tower B | programmed | steady", "Private"],
            ["Other", "140", "G5 | tower A | required | pulse", "Private"]
        ])]);
        var text = Attachment.FromUtf8("code.txt", "X3 | tower B | required | slow\n"u8);
        var schemas = WorkSchema.Discover(item, [book, text]);
        var sheet = Assert.Single(schemas[0].Sheets);
        Assert.Equal("Ledger", sheet.Name);
        Assert.Equal("number", sheet.Columns[1].Type);
        Assert.Null(sheet.Columns[3].Header);
        Assert.Equal(new WorkRecordFilter("tower B", "programmed"), Assert.Single(schemas[0].Fields));
        Assert.Equal(new WorkRecordFilter("tower B", "required"), Assert.Single(schemas[1].Fields));
        string json = JsonSerializer.Serialize(schemas);
        foreach (string value in new[] { "slow", "steady", "265", "Confidential", "Private", "Hidden data", "tower A" })
        {
            Assert.DoesNotContain(value, json);
        }
        Assert.Empty(WorkSchema.Discover(item with { Web = true }, [book, text]));
        Assert.Empty(WorkSchema.Discover(item, [text, book]));
    }

    [Fact]
    public void DiscoversCurrentPageWithoutLeakingSupersededMeasures()
    {
        var item = TaskFor("Read available and reserved lime from the current signed page.") with
        {
            Files = [new("supply.pdf", "a"), new("cost.csv", "b")]
        };
        var pdf = Attachment.FromPdf("supply.pdf", new PdfTextDocument(
            ["Archive - superseded\nP1 | lime | reserved | 72", "Current - signed\nP2 | lime | available | 408"]));
        var csv = Attachment.FromSheets("cost.csv", [new TableSheet("Other", [["Amount"], ["31"]])]);
        var schemas = WorkSchema.Discover(item, [pdf, csv]);
        Assert.Equal(2, schemas[0].Pages);
        Assert.Equal(2, schemas[0].SignedPage);
        Assert.Equal(new WorkRecordFilter("lime", "available"), Assert.Single(schemas[0].Fields));
        Assert.Null(Assert.Single(schemas[1].Sheets).Name);
        Assert.Equal("number", schemas[1].Sheets[0].Columns[0].Type);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResolvesSwappedConditionsWithoutCrossingReadBoundaries(bool parallel)
    {
        var item = TaskFor("Does the programmed signal for tower B match its required signal? Give yes or no.\n" +
            "Give three plain lines: Result: <answer>, exact row from a.txt and exact row from b.txt") with
        {
            Parallel = parallel
        };
        var first = Attachment.FromUtf8("a.txt", "G4 | tower B | programmed | steady"u8);
        var second = Attachment.FromUtf8("b.txt", "X3 | tower B | required | slow"u8);
        var schemas = WorkSchema.Discover(item, [first, second]);
        var intent = WorkIntent.Create(item, schemas);
        Assert.NotNull(intent);
        string plan = $$"""
            {"steps":[{"kind":"read","file":"a.txt","instruction":"Find required","parallel":false},
            {"kind":"read","file":"b.txt","instruction":"Find programmed",
            """ + $$"""
            "parallel":{{(parallel ? "true" : "false")}} },
            {"kind":"answer","instruction":"Compare"}]}
            """;
        var compiled = WorkPlanner.Parse(item, plan, intent);
        Assert.Contains("tower B | programmed", compiled[0]);
        Assert.DoesNotContain("required", compiled[0]);
        Assert.Contains("tower B | required", compiled[1]);
        Assert.DoesNotContain("programmed", compiled[1]);
        Assert.Equal(parallel, WorkGraph.Concurrent(compiled[1]));
        Assert.Null(WorkIntent.Create(item with { FixedOperands = true }, schemas));
        Assert.Null(WorkIntent.Create(item with { Web = true }, schemas));
        var ambiguous = Attachment.FromUtf8("a.txt",
            "G4 | tower B | programmed | steady\nG5 | tower B | required | slow"u8);
        Assert.Null(WorkIntent.Create(item, WorkSchema.Discover(item, [ambiguous, second])));
    }

    [Fact]
    public void RecoversAnEmptySelectionOnlyFromACompleteEligibleObservation()
    {
        var item = TaskFor("Does the recorded gate match the assigned gate? Give yes, no or unknown.") with
        {
            Steps = ["[file:a.txt] Read", "[file:b.txt] Read", "Report"]
        };
        const string row = "L1 | gate | assigned | not recorded";
        var entry = new WorkEvidence { Step = 1, Sources = [new("S1.1", "read_file", "a.txt", row, "", true)] };
        const string empty = """{"facts":[],"question":"","conflict":"","needsLookup":false}""";
        Assert.Empty(WorkFactCodec.Extract(empty, entry, "a.txt", out _, out bool possible));
        Assert.True(possible);
        Assert.Equal(row, Assert.Single(WorkReadRepair.Recover(item, entry)!.Value).Quote);
        Assert.Null(WorkReadRepair.Recover(item with { Goal = item.Goal.Replace(" or unknown", "") }, entry));
        Assert.Empty(WorkFactCodec.Extract(empty.Replace("false", "true"), entry, "a.txt", out _, out possible));
        Assert.False(possible);
    }

    [Fact]
    public void SearchResultDoesNotCompeteWithOneVerifiedPage()
    {
        const string quote = "M2 | lot J | assigned | Oak";
        const string response = """{"facts":["M2 | lot J | assigned | Oak"]}""";
        const string document = "desks.pdf";
        var search = new WorkSource("S1.1", "pdf_search", document, quote, "", true);
        var page = new WorkSource("S1.2", "pdf_read_page", document,
            "Page 1/2 · offset=0 · end of page\nCurrent - signed\n" + quote, "", true)
        { CurrentSignedPage = true };
        var evidence = new WorkEvidence { Step = 1, Sources = [search, page] };
        var fact = Assert.Single(WorkFactCodec.Extract(response, evidence, document, out _, out _, signedPage: true));
        Assert.Equal("S1.2", fact.SourceId);
        Assert.Equal(quote, fact.Quote);
        Assert.Equal(page.Id,
            Assert.Single(WorkFactCodec.Extract(response, evidence, document, out _, out _)).SourceId);
        foreach (var other in new[] { page with { CurrentSignedPage = false }, page with { Truncated = true },
            page with { Origin = "other.pdf" }, page with { Excerpt = page.Excerpt + " extra" } })
        {
            var invalid = evidence with { Sources = [search, other] };
            Assert.DoesNotContain(WorkFactCodec.Extract(response, invalid, document, out _, out _, signedPage: true),
                candidate => candidate.SourceId == page.Id);
        }
        var repeated = evidence with { Sources = [search, page, page with { Id = "S1.3" }] };
        var repeatedFacts = WorkFactCodec.Extract(response, repeated, document, out _, out _, signedPage: true);
        Assert.Equal(page.Id, Assert.Single(repeatedFacts).SourceId);
    }

    [Theory]
    [InlineData("read_file")]
    [InlineData("table_read")]
    public void DeduplicatesReobservedRowsWithoutDroppingDistinctValues(string tool)
    {
        const string first = "A1 | gate | assigned | Green";
        const string second = "A1 | gate | assigned | Blue";
        var task = TaskFor("Read the assigned gate.") with { Steps = ["[file:a.txt] Read", "Report"] };
        var source = new WorkSource("S1.1", tool, "a.txt", first, "", true) { Cells = [first] };
        var copy = source with { Id = "S1.2" };
        var other = source with { Id = "S1.3", Excerpt = second, Cells = [second] };
        var entry = new WorkEvidence
        {
            Step = 1,
            Sources = [source, copy, other],
            Facts = [new WorkFact("F1.1", copy.Id, first)]
        };
        var rows = WorkRow.Read(task, entry).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal(copy.Id, rows[0].Source.Id);
        Assert.Equal(second, rows[1].Quote);
        Assert.NotEqual(rows[0].Key, rows[1].Key);
        Assert.Equal(3, entry.Sources.Length);
        string response = JsonSerializer.Serialize(new { facts = new[] { first } });
        Assert.Equal(source.Id, Assert.Single(WorkFactCodec.Extract(response, entry, "a.txt", out _)).SourceId);
    }

    [Fact]
    public void AdaptiveFallbackKeepsOnlyVerifiedObservationsAndCannotSwitchTwice()
    {
        const string goal = "Does the recorded gate match the assigned gate? Give yes, no or unknown.\n" +
            "Give three plain lines: Result: <answer>, exact row from a.txt and exact row from b.txt";
        var item = TaskFor(goal) with
        {
            Route = new(WorkStrategy.Single, "initial"),
            State = WorkState.Running,
            Validate = false,
            Steps = [WorkRoute.DIRECT_STEP],
            Requests = 3,
            Tokens = 121,
            Tools = 2
        };
        var read = ToolExecution.FromText(new(new("call"), "read_file", "{}"), "A1 | gate | recorded | 6")
            .WithDocument("a.txt", "a.txt");
        var fallback = Assert.IsType<WorkItem>(WorkFallback.Checked(item, [read]));
        Assert.True(fallback.Validate);
        Assert.Equal(WorkStrategy.Single, fallback.Route!.FallbackFrom);
        Assert.Equal(WorkStrategy.CheckedSequential, fallback.Route.Strategy);
        Assert.Equal((3, 121L, 2), (fallback.Requests, fallback.Tokens, fallback.Tools));
        Assert.Equal(WorkValidation.ACCEPT, WorkValidation.Check(fallback, Assert.Single(fallback.Buffered)));
        Assert.Null(WorkFallback.Checked(fallback, []));
        Assert.Null(WorkFallback.Checked(item with { MissingUsage = true }, []));
        Assert.Null(WorkFallback.Checked(item with { Web = true }, []));
        Assert.Null(WorkFallback.Checked(item with { Requests = item.Limits.MaxRequests - 1 }, []));
        Assert.Null(WorkFallback.Checked(item with { Route = null }, []));
        Assert.Null(WorkFallback.Checked(item with { State = WorkState.Cancelled }, []));
        var sibling = Assert.Single(fallback.Buffered);
        var parallel = item with
        {
            Route = new(WorkStrategy.CheckedParallel, "parallel"),
            Parallel = true,
            Validate = true,
            Steps = ["[file:a.txt] Read", "+ [file:b.txt] Read", "Report"],
            Buffered = [sibling]
        };
        var ordered = Assert.IsType<WorkItem>(WorkFallback.Sequential(parallel, 2));
        Assert.Equal(sibling, Assert.Single(ordered.Buffered));
        Assert.False(ordered.Parallel);
        Assert.Equal("[file:b.txt] Read", ordered.Steps[1]);
        Assert.Equal(WorkStrategy.CheckedParallel, ordered.Route!.FallbackFrom);
        Assert.Null(WorkFallback.Sequential(ordered, 2));
        Assert.Null(WorkFallback.Sequential(parallel with { ConnectorId = "external" }, 2));
        Assert.Null(WorkFallback.Sequential(parallel with { Tools = item.Limits.MaxTools }, 2));
    }

    private static WorkItem TaskFor(string goal) => new()
    {
        Name = "typed",
        Goal = goal,
        Model = "m",
        Provider = "local",
        Limits = new WorkOptions(),
        Files = [new("a.txt", "a"), new("b.txt", "b")],
        Validate = true
    };
}
