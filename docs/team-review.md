# Experimental specialist review

The CLI and [SealBot](sealbot.md) keep Single as the default. Use `--team` to ask a second agent to check a draft.
Both agents use the same configured model. Each review sends a separate request with a selection
of evidence. The reviewer starts a fresh session and can repeat the worker's mistakes.

```powershell
$env:SimpleAgent__MaxTurns = '4'
dotnet run --project src/SimpleAgent -- ask --team --no-web --file examples/data-query/orders.csv "How many orders are there?"
```

## Roles and limits

1. [AgentRunner](../src/SimpleAgent.Logic/ResearchRunner.cs) reserves one turn, then starts the usual
   Microsoft Agent Framework `HarnessAgent`. Research can use up to three turns in the example above.
   The final research turn must produce the draft. The total limit must be at least two.
2. [ReviewAgent](../src/SimpleAgent.Logic/Workflows/ReviewAgent.cs) creates a fresh `ChatClientAgent`
   session. For a table it asks the reviewer to check filters, units, grouping and calculations.
   For other tasks it asks for a reasoning, date and format check. The reviewer has no tools or previous
   response ID. The Responses provider disables storage on this call.
3. The reviewer receives the escaped question, draft, source URLs and successful tool arguments and outputs.
   The handoff is limited to 32,768 UTF-16 code units. An oversized question and draft stop the review.
   When tools returned evidence, URLs get up to a quarter of the remaining space. Identical results
   with the same tool name and arguments appear once. [Question overlap](context.md#review) ranks
   passages, with newer results first on ties. If the results overflow, space is shared across up to
   four high-ranked results at a time. Marked excerpts keep complete tool arguments. Entries can be
   skipped when even the arguments are too large. Treat this partial evidence as untrusted.
4. The host checks a typed decision before displaying an answer. See [structured decisions](#structured-decisions).
   The result retains research receipts and sources. Turns and reported token counts include both agents.
   [Local diagnostics](developer-experience.md) show the review request under `agent.review`.

In the CLI, use `--team` with standalone `ask` or `eval gaia`. The CLI rejects combining it with `--workflow`, MCP,
clarification, memory, named sessions, checkpoints or report export via `--out`. Evaluation metrics via
`--report` and local trace recording via `ask --record` remain available.

## Structured decisions

The CLI and SealBot use `IChatClient` with a strict `review_decision` JSON Schema on both Responses
and Chat Completions. A compatible endpoint must support structured outputs for Team.
The [host](../src/SimpleAgent.Hosting/Hosting/ReviewFormat.cs) checks the schema again locally.
Each visible tool output has a one-based ID in the execution list. For example, given
`<evidence id="1" tool="read_file">` with the output `Sealed crates = 17`, a reviewer could return

```json
{
  "verdict": "correct",
  "correction": "17",
  "reason": "The draft used the total crate count.",
  "evidence": [{ "id": 1, "quote": "Sealed crates = 17" }]
}
```

- `approve` keeps the draft. `uncertain` signals insufficient evidence. Both require a null correction.
- `correct` requires a nonempty replacement and at least one exact quote from a visible output.
  A source URL alone cannot justify a change. Matching confirms provenance but cannot prove the reasoning.
- SealBot checks recognized widget fences against its existing typed rendering contracts.
- Duplicate keys, unexpected fields, invalid references and malformed decisions retain the draft.
  Unsupported schemas, incomplete transport responses and attempted reviewer tool calls still fail the run.

For rejected decisions, [local reports](evaluation.md#review-rejections) distinguish invalid JSON,
missing evidence, mismatched passages and other validation failures. The
[v2.16.1 pilot](conflicting-evidence.md#v2161-pilot) shows why even a correction with six verified
quotes can still be wrong.

## Evidence repair

An `uncertain` decision can trigger [one more research pass](../src/SimpleAgent.Logic/Workflows/ReviewWorkflow.cs).
The initial draft, both reviews and the repair share the original turn, token and tool limits. After
the first review, at least three turns must remain for a lookup, a revised draft and a second review.
For example, a two-turn draft needs a total budget of at least six turns to allow repair.

The worker resumes its own draft. The host asks it to check the evidence again without passing
the reviewer's free-form reasoning as instructions. Report writes, clarification and external tools
are unavailable during repair. A second review requires new evidence and remaining token capacity.
For file questions, the new result must come from a document tool. Identical successful tool receipts
and repeated source URLs do not count as new evidence.

A changed draft needs a verified quote even if the second verdict is `approve`. If the second
decision is invalid or uncertain, or the worker finds no new evidence, the initial answer stands.
A transport failure or interrupted worker turn still fails the task. The [evaluation report](evaluation.md#review-outcomes)
compares all three answers. SealBot shows verdicts in Activity and adds the reason in Trace.

## Pilot results

The [predeclared comparison](workflows.md#predeclared-team-comparison) used `gpt-5.4-mini` through
OpenAI Responses, with web access disabled. Each task ran once per mode, single first, with four requests
available for each run. The local official GAIA scorer graded only the final answer. These are repository
examples. They do not measure performance on the full GAIA benchmark.

| Task | Single correct | Team correct | Requests (single / team) | Reported tokens (single / team) | Elapsed ms (single / team) |
| --- | --- | --- | --- | --- | --- |
| `night-shift` | Yes | Yes | 3 / 4 | 4,402 / 3,741 | 8,714 / 5,377 |
| `sample-xlsx-orders` | Yes | Yes | 3 / 4 | 6,571 / 5,293 | 6,448 / 5,646 |
| `regional-percent-decline` | Yes | Yes | 3 / 4 | 6,874 / 6,181 | 5,267 / 5,925 |
| `purchase-streak` | Yes | Yes | 3 / 4 | 6,916 / 5,640 | 5,752 / 6,482 |
| **Total** | **4/4** | **4/4** | **12 / 16** | **24,763 / 20,855** | **26,181 / 23,430** |

All eight runs completed with zero tool errors. The two modes used the same tool sequence for each task.
The team used four additional requests. It reported fewer tokens overall, with a shorter total elapsed
time in this sample. The turn reservation changes the context available to the worker. A single run in
fixed order cannot establish a latency or cost advantage.

**Release decision.** The baseline already answered every task correctly. The team could not meet the
strict accuracy improvement criterion. Version 2.9.0 keeps review opt-in. Before considering a major
release, choose harder held-out tasks and repeat paired trials in varied order under a new budget.

The [paired evidence benchmark](conflicting-evidence.md) provides eight additional tasks and a
counterbalanced schedule for the next comparison. Its offline checks do not measure model accuracy.

## Reproduce the comparison

Use the [evaluation setup](gaia.md#evaluate-a-gaia-split) to prepare the official scorer and activate the Python environment.
The first two commands below build the CLI and validate the inputs offline after dependency restore.
The third sends up to 32 paid provider requests using `OPENAI_API_KEY`.

```powershell
dotnet build src/SimpleAgent -c Release
python -I build/team-pilot.py
python -I build/team-pilot.py --live
```

The [pilot script](../build/team-pilot.py) clears inherited model and telemetry settings, selects the four
fixtures and sets the same model and turn ceiling for both modes. Each process also has a four-request
HTTP budget. The script stops on an incomplete run. It refuses to reuse an output directory.
Keep the detailed reports and logs under `obj/team-pilot` private. The `summary.jsonl` file contains
the scores, usage and timings without prompts or answers.
