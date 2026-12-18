# Autonomous research tasks

[README](../Readme.md) · [CLI reference](cli-reference.md) · [Single-run checkpoints](durable-execution.md)

A task starts with a goal. One structured model request creates a plan. A fresh Microsoft Agent
Framework Harness session runs each step. A [checked document read](checked-documents.md) sees
its own instruction and file. The final step uses the original goal and prior results. Completed steps survive restarts.

## SealBot

Choose [Deep Research](deep-research.md) for a reviewed investigation with a written brief,
question coverage, bounded cross-checks and independent evidence review. It always pauses
after planning and is ineligible for scheduling. The standard task controls below apply
when Deep Research is off.

Open the checklist icon beside **Trace**. Choose **New task**, give it a unique name, describe the
deliverable and select any files. **Allow web research** is off by default. **Start task** makes
a planning request in manual mode. Leave the review checkbox selected to inspect the plan before execution.

Select **Choose a strategy automatically for local files** to use
[adaptive routing](routing.md#adaptive-saved-tasks). Only the goal and attachments participate.
Turn it off to restore manual settings. The task overview shows the saved strategy and reason.
Reviewing a Single plan uses no model requests. Checked plans use the regular planning request.

![A paused task in SealBot with two example results and one pending step](sealbot-tasks.png)

Open **Plan** and use **Edit plan** to change the remaining steps, one per line. **Save steps** keeps completed results.
**Resume** advances the task. **Pause** stops after the current step or active group. **Retry** restarts a failed step.
**Cancel task** requires confirmation and is permanent. **Export Markdown** writes the final answer
to a new file you select. Close the task window to continue chatting while the task runs. The checklist button is highlighted
during execution. Open it again to follow progress. SealBot runs one background task at a time.
The [dashboard](#agent-dashboard) also shows tasks from the independent [schedule worker](#schedule-worker).
Exiting the app requests a pause and waits for the worker. No separate Windows service is installed.
The CLI and desktop use the same local database. Use **Refresh** to see changes from another process.

## Try a task

The following example makes live model calls during start and resume. All inspection, editing and
export commands work offline.

```powershell
dotnet run --project src/SimpleAgent -- task start sales --plan-only --file examples/data-query/orders.csv "Summarize monthly orders and flag surprising months."
dotnet run --project src/SimpleAgent -- task show sales
dotnet run --project src/SimpleAgent -- task edit sales "Count orders by month." "Write a Markdown summary, including the totals and any anomalies."
dotnet run --project src/SimpleAgent -- task resume sales
dotnet run --project src/SimpleAgent -- task export sales sales.md
```

Omit `--plan-only` to continue immediately. Web access requires `--web` before the goal.
Repeat `--file` for up to eight distinct local TXT, MD, PDF, DOCX, CSV, XLSX or JSON files.
Normal reader limits apply. Keep the originals in place. The worker verifies their SHA-256 digests
before each attempt. A changed input stops execution. Use a fresh name for a new task.

| Command after `task` | Effect |
| --- | --- |
| `list` or `show NAME` | Inspect saved tasks or read the plan and all completed results. |
| `pause NAME` | From another terminal, ask the executor to stop after the current step. |
| `resume NAME` | Continue the next unfinished step with the original provider and model. |
| `edit NAME "step" ...` | Replace the entire pending portion of a paused or failed plan. Keep at least one pending step. |
| `answer NAME "reply"` | [Answer a blocking question](#answer-a-question) offline. Resume separately. |
| `evidence NAME` | Inspect [sources and claims](#step-evidence) in JSON. This output may contain private data. |
| `stats NAME` | Print a JSON summary and per-request timeline without task content. |
| `replan NAME` | Propose a revised set of pending steps based on the completed results. |
| `retry NAME` | Retry a failed attempt with the remaining budget. |
| `cancel NAME` | Permanently prevent further commits. A provider request already sent may still be billed. |
| `export NAME report.md` | Publish the completed answer to a new Markdown file. Existing files are never replaced. |

Ctrl+C requests an immediate pause. A paused execution returns exit code 3. An interrupted or
retried step starts from its beginning. Previously committed steps are never automatically rerun.
The [lower-level journal](durable-execution.md) separately supports replaying individual tool calls
within one `ask` invocation.

## Replanning

If a lookup uncovered a missing assumption, pause and choose **Replan** in SealBot or run
`task replan sales` in the CLI. This makes one structured planning request using the saved goal,
previous plan, filenames and completed evidence. The new proposal replaces only the unfinished
steps. Review it before resuming. Open **Plan** and use **Edit plan** instead to supply changes without a model call.
A failed or interrupted replan keeps the old steps until a new proposal succeeds or you edit them.

The executor holds an exclusive lock per task. If a process stops unexpectedly, opening the task
or refreshing the list checks whether its lock is free. An orphaned run becomes **Paused**.
Recovery never sends a model request. Resume only when you are ready to repeat the incomplete step.

## Usage and costs

Open **Timeline** on a saved task to inspect each model request, including the planner.
The task duration covers active execution. Each row measures only a model request. The tool
counts include local dispatches and hosted searches observed on that turn. For the Responses API,
a confirmed search consumes a tool call even if the stream disconnects or the final output omits it.
Repeated confirmations with the same search ID count once. Without IDs, the reader uses the
minimum number of distinct searches confirmed by the stream. Progress notices alone do not count.
If the stream ends after a confirmed search without reporting token usage, the task keeps the
search charge and blocks further requests because the token cost is unknown.

The timeline retains token counts from incomplete or malformed terminal responses when the provider
supplies them. An absent total remains unknown and prevents the task from spending more against an
unverified token budget. A connection failure before the reply can still leave an open request
without usage. No local estimate replaces missing token counts.

![Example task timeline in SealBot with illustrative token prices](sealbot-task-timeline.png)

Use `task stats NAME` to inspect the same measurements offline. It omits goals, file paths,
tool arguments and outputs, provider IDs and answers. The task database still contains the original
records. Enable [OpenTelemetry](developer-experience.md) to follow execution in an external collector.

```powershell
$stats = dotnet run --project src/SimpleAgent -c Release --no-build -- task stats sales | ConvertFrom-Json
$stats.timeline | Format-Table number, phase, step, duration_ms, input, output, tools, tool_errors
```

Estimates are off by default. To enable them, set both `SimpleAgent__Tasks__InputUsdPerMillion`
and `SimpleAgent__Tasks__OutputUsdPerMillion` to your provider's USD rates before creating a task.
The task saves these rates for later attempts. For example, with hypothetical rates of 1 and 2,
a request using 1,000 input and 500 output tokens would cost an estimated $0.002.

This calculation ignores discounts, cached pricing, tool fees and taxes. Incomplete requests,
missing usage breakdowns, inconsistent counts and tasks with legacy history have an unknown total
cost. The CLI reports `null` in that case. No model request is needed to view usage.

## Limits and data

| Environment setting | Default | Scope |
| --- | ---: | --- |
| `SimpleAgent__Tasks__MaxRequests` | 24 | Started model turns, including planning and retries |
| `SimpleAgent__Tasks__MaxTokens` | 100000 | Cumulative reported tokens |
| `SimpleAgent__Tasks__MaxTools` | 48 | Hosted searches and local tool calls |
| `SimpleAgent__Tasks__MaxMinutes` | 20 | Active time across attempts |

Task snapshots and schedule templates use schema 1. Each stored policy must include every tool
permission. Missing permissions or unknown versions prevent execution. Unversioned tasks without
a policy retain their original migration path and acquire a version when a policy is first saved.

A total alone is accepted. If both input and output are present they must add up to the total.
Contradictory reports stop execution as missing usage and cannot replenish a budget on restart.

Saved evidence must refer to a completed step, with distinct source and fact identifiers and
resolvable references. A rejected draft belongs to the next step. Legacy steps may omit findings.

An approval or denial sent after the executor exits is rejected. The interrupted task is
paused and its expired request is cleared even when the decision is the first command after a crash.

SealBot checks the revision loaded by the editor when saving a plan. Refresh after a conflict
before reapplying your edits. The direct CLI edit command replaces the current pending steps.

Task names are case-sensitive in storage and execution locks. Current workers can execute
`Demo` and `demo` independently. An older worker still holds its original exclusive filename lock,
which can temporarily block both names on case-insensitive file systems.

SealBot checks the displayed revision before scheduling, resuming or replanning. Refresh a stale view
and review the changes before confirming again. CLI commands by name use the latest stored revision.

Schema 1 requires every stored limit and policy ceiling, including explicit null values for optional
limits. Legacy snapshots without a version retain their original defaults.

Versioned tasks also require explicit execution state, control flags, usage counters and progress history.

Saved facts and resolved claims must quote their original observation. Calculations require exact
result text and may only reference previously committed facts.

Restoring or scheduling a task validates pending file bindings, formulas, parallel groups and reply history.

Persisted price estimates must match the saved token breakdown and rates. Missing estimates remain unknown.

Planning, research and review share token validation. Invalid reported breakdowns cannot be
converted to a charge based only on the total.

Validation routes use a typed finding and an optional fact identifier. Saved drafts retain their original
reason text and repair metadata across upgrades. The host never parses a stored message to choose a route.

A checked table or PDF quote must match a complete observed cell or page line, even with only one source.

A repeated envelope or claim field makes a step response unstructured. A later field cannot clear a question.

Saved local formulas are replayed from the preceding facts. The operation, inputs and recorded answer must agree.

Versioned tasks retain explicit ownership, scheduling and resource fields. An unbound Codex task cannot be scheduled.

SQLite records the snapshot version separately on tasks and schedules. A mismatched record or a stored policy with missing ceilings requires review before reuse. Existing pre-policy tasks remain readable.

Desktop cancellation verifies the reviewed revision or the active attempt. Removing a trigger also checks its unique registration and due time, including replacements with identical settings.

The task saves these limits at creation. Resume, retry, replan and scheduled runs use the lower
saved and current limits for requests, tokens, tools, active time and parallelism. Prior usage counts
against the tightened limits. The per-step `SimpleAgent__MaxTurns` ceiling follows the same rule.
Plans saved before 3.1.14 adopt the current turn limit when first resumed. Each scheduled copy uses
its template and dispatch host independently. Prices stay fixed and queue quotas belong to the worker.
A workflow requirement from either host applies to manual plans. Adaptive plans require a host
without forced workflow mode. The plan holds up to eight steps. Reported token limits are checked between requests.
A response can cross the limit. Missing usage stops the run. Unreported charges and time since
the last checkpoint after a crash cannot be reconstructed. These limits cannot guarantee a price.

Only the user selects files and enables web access. The planner has no tools. By default the worker has no
MCP connections, report writer, chat history or implicit chat memory. Exporting is
a separate user action. A provider may receive the goal, filenames, document evidence and prior
results. The unencrypted database under `%LOCALAPPDATA%\SimpleAgent\tasks\tasks-v1.sqlite` contains
goals, paths, digests, plans and responses. Treat it as sensitive and trusted local data.

## Step evidence

Checked answers must support a whole quantity within one occurrence of the quote.
For example, `Mass 175 kg; row 17` cannot support `Mass 17`. Scientific notation and
three-digit groups separated by spaces (including nonbreaking and narrow nonbreaking spaces)
count as one number. Preserve the separators when quoting. Use tabs or separate lines for
independent numeric columns. Currency and scale words belong to the same quantity.

Use `task evidence NAME` offline to read the JSON records for completed steps. The engine saves
up to twelve successful observations or citations per step, with at most 1,024 characters per field.
Each source has a task-local ID such as `S1.1`. The detail contains the executed equation or arguments.
Treat this output and the SQLite file as sensitive. They may include original document text.
Only selected filenames are added by the host. Multi-document operations may list the input set.

The worker provides a Markdown answer, claims, assumptions, conflicts and open questions together.
For example, a calculator result of 6 can accompany this entry in the saved claims array.

```json
{"Claim":"Total 6","Quote":"6","SourceId":"S1.1"}
```

The host resolves a claim only if the quote matches one successful observation for the named tool
or a specific previous source. Calculations require a complete result match. Citation titles alone
do not qualify. A match establishes provenance, not logical entailment. Unmatched claims keep a null ID.
The next step and replanner receive the recorded findings as untrusted context. Legacy steps remain
readable without backfilled evidence. Plain text answers have `Structured=false`.
Malformed step control fields stop the task for review even without validation. Direct single answers may contain JSON.

## Checked tasks

Select **Require quoted evidence** in SealBot or run `task start sales --validate --file orders.csv "Summarize orders"`.
This is opt-in. The saved setting persists across attempts. It works independently of the per-run evidence workflow.

A local Microsoft Agent Framework workflow checks each structured response before committing it.
It requires the worker to report completion, identify at least one claim in the answer, link every
reported claim to an observation and include the calculator output as a distinct number when citing it.
When a claim consists of a single number, that number must occur as a distinct token in the excerpt,
the quote and the answer. The final step of a file task must reference document evidence. Checks cover reported claims only.
The model still judges goal completion, and matched excerpts can be interpreted incorrectly.

A missing or inconsistent result permits one fresh attempt on that step. A reported conflict can instead
trigger one revised plan, which stops for review. Both use the original remaining budget. A rejected
draft stays outside the committed results. Inspect it with `task show NAME`. Use `task edit`, `task replan`
or `task resume` after reviewing the issue. An exhausted budget requires a new task. A live command that
stops for review returns exit code 3. No rejected draft can be exported as a completed report.

### Local checks for two documents

For coded rows such as `R7 | jade | loose | 272`, the host can match the category and condition
in the question against complete records in the saved observation. It identifies each row by
filename, file digest and literal text. A calculation can bind to a unique matching fact even
when the reader listed another row first. The evidence stores the effective formula. Manually
edited steps keep their exact references.

If the reader omitted a matching row, the host can recover it from a complete local observation.
A name lookup can retain several candidates for the final comparison. A blocking question, a conflict
or a truncated observation prevents this recovery. If another read is necessary, the reader gets
the failure category and any unambiguous fields from its own file.

For an explicit three-line request with `Result: <answer>` and two quotes, the host can render a
unique supported result directly. It still checks the claims and any calculator inputs. Inspect
`RenderedLocally` and `RecoveredRows` on the step evidence. Other tasks keep the usual synthesis
path. A matching row alone cannot establish that the planner picked the right arithmetic operation.

### Planning from document structure

With file reads allowed, the checked planner can inspect a bounded description of the selected
files. For workbooks and CSV tables it includes sheet and column positions, selected labels and
inferred types. For a PDF it includes the page count and the current signed page when identifiable.
For coded records in text, tables and PDF pages, it can also include categories and conditions
mentioned in the question. Sampling covers up to eight documents, three sheets, twelve columns
and 64 rows per sheet. These hints can miss fields outside the sample. They cannot serve as citations.

For example, one document may list the programmed signal for a tower and another its required
signal. When a three-line comparison identifies one field per file, the host binds each read to
its own field. The reader still has to observe the actual record. A manual edit, ambiguous fields
or an unsupported question keeps the regular planning path.

A two-operation plan can identify quantities by filename. For example, a planner can express
the number of packs after adding one full pack to the loose stock as follows.

```json
{
  "kind": "expression",
  "operation": "divide",
  "left": { "operation": "add", "left": "stock.txt", "right": "pack.xlsx" },
  "right": "pack.xlsx"
}
```

The compiler resolves files to the two planned reads, emits the intermediate calculation and uses
its output as the dividend. Execution still requires verified operands and the calculator. Existing
fact references and saved plans remain supported.

Single can reorder a reversed pair of verified coded records and correct a direct yes/no comparison
when both observations identify the same category. The original model output remains available in
`RunResult.ResearchAnswer`. Neither path treats missing values as equality. An empty selection can
be recovered from a complete checked observation if the reader reported no conflict or question.
A fully supported local report can finish at the request cap without another model call.

## Answer a question

If the worker reports a blocking question, a task enters `WaitingForInput` in either mode.
The current draft is held back. The normal live exit code for a pause is 3. In SealBot, type a
decision and choose **Save answer**. In the CLI, inspect the question and save a reply offline.

```powershell
dotnet run --project src/SimpleAgent -- task show sales
dotnet run --project src/SimpleAgent -- task answer sales "Use the audited report for revenue. Compare both sources."
dotnet run --project src/SimpleAgent -- task resume sales
```

Saving a reply leaves the task paused. Resume starts the unfinished step again, sharing saved
decisions with the model. The same file permissions and remaining budget apply. Replanning also sees
your decisions. Questions can contain untrusted text. Keep secrets out of replies, the local database
and shell history. Cancel the task if you do not want to answer.

## Research workspace

Open a saved task from the checklist beside **Trace**. The six sections share the same saved state.

| Section | Contents |
| --- | --- |
| Overview | Next action, source and claim counts, remaining work and configured limits |
| Plan | Completed results, pending instructions and any draft held for review |
| Evidence | Saved excerpts with tool arguments, document names, citations and calculator equations |
| Findings | Reported claims, conflicts, assumptions and your answers |
| Timeline | Per-request timing, tool calls, errors, token use and optional price estimates |
| Report | Completed answer with links for its reported claims |

![Inspecting claims in the SealBot research workspace](sealbot-task-findings.png)

Select **View S1.1** beside a claim to inspect the corresponding saved observation.
**All sources** returns to the full list. Links stay inside SealBot and never open untrusted files
or URLs. Markdown export still writes just the completed answer. Screenshots use illustrative data.

![Source excerpts saved for a research task](sealbot-task-evidence.png)

## Offline evaluation

Run the deterministic task suite without credentials or network inference.

```powershell
dotnet test tests/SimpleAgent.Tests -c Release --filter FullyQualifiedName~AutonomousEvaluationTests
Get-Content tests/SimpleAgent.Tests/bin/Release/net10.0/evaluation-results/autonomous.jsonl |
    ForEach-Object { $_ | ConvertFrom-Json } |
    Format-Table task_id, status, answer_correct, citation_coverage, repairs, replans, requests, tokens
```

| Case | Expected outcome |
| --- | --- |
| `sum` | Reuse the prior calculation in the final answer. |
| `correct` | Reject 119 for 12 + 7, repair once, then return 19. |
| `unsupported` | Reject a fabricated source and stop after an unsuccessful repair. |
| `budget` | Stop for review without another request. |
| `decision` | Wait for input and resume with the saved quantities. |
| `conflict` | Replan after conflicting results and wait for explicit resume. |
| `misread` | Reject 71 even though the excerpt correctly says 17. |
| `document` | Read the file and reference the observed count of 17. |

The [test scenarios](../tests/SimpleAgent.Tests/Evaluation/AutonomousEvaluationTests.cs) use
scripted HTTP responses with real local tools, the harness, workflow, SQLite store and task budgets.
The ordinary test job runs them and publishes `autonomous.jsonl` in the `agent-evaluation` artifact.
The suite checks exact final answers, expected review stops, source coverage, error correction,
replanning, clarification and request limits. Coverage measures linked claims among those explicitly
reported in committed steps. It is undefined when no claims were committed. Each simulated request
reports seven tokens. These results test orchestration and regression behavior, not live model quality.

## Quantitative checks

Checked tasks compare numbers in reported sentences with exact excerpts and reject numerical spans
missing from the claim list. The checker recognizes decimal commas and points, signs, percentages and
common English and Russian unit abbreviations. Use the same unit spelling as the source. Calculator
receipts establish the number only. Keep units in the source evidence. Avoid numbered Markdown lists
in checked answers. File reads preserve the selected filename, PDF page reads include the page header
and worksheet operations retain observed sheet and range information when available.

These are conservative checks. They do not prove interpretation, identify every unit or establish
coverage of qualitative statements. The worker's completion assertion is still a self-assessment.

## Task resources

Use **Choose library** when creating a SealBot task. Review the skill manifest and choose the
documents for this task. Enter a memory profile only when those notes should be shared.
The CLI accepts the same inputs separately.

```powershell
dotnet run --project src/SimpleAgent -- task start dispatch --plan-only --knowledge policy.txt --skill ./dispatch-review --profile audit "Check dispatch records"
```

Repeat `--knowledge` for searchable documents. Knowledge and ordinary attachments share the eight-file
limit. Planning receives relevant passages and each step uses local retrieval. The task copies resolved
skill instructions and matching notes from the named profile at creation, using local keyword recall.
They remain in the unencrypted task store after profile changes and may be sent to the model on resume.
The chat library and memory defaults are never inherited. Keep the approved source files unchanged.

## Task MCP permissions

Set `SimpleAgent__Tasks__McpConfig` to a trusted [MCP configuration](mcp.md) with an explicit
nonempty `tools` list on every server. Choose **Connect configured task MCP servers** or pass `--mcp`.
This can start the configured programs at task startup. The saved fingerprint must match on resume.
The host's external-tool policy still applies. Never include a destructive or general-purpose executor
in the allowlist. Destructive hints and common deletion names are also filtered. Server metadata must be trusted.

Only tools explicitly advertised as read-only can run without a decision. Set `requireApproval` on
the server to review those too. Inspect the server name, operation and JSON arguments in SealBot
before **Allow once** or **Deny**. CLI users can inspect `task show NAME` and use
`task approve NAME ID` or `task deny NAME ID` from another terminal. Approval expires with the live
executor and consumes task time. A crash after sending a request can leave its effects unknown.
Check the remote system before approving a similar action again. Arguments may be stored locally.

## Lookup and completion

An intermediate lookup can finish while the overall goal remains open. The final step still
requires a complete answer. A checked, local-only task can use its one step repair for a
question explicitly marked as a missing lookup on a bound intermediate step. A repeated
question, a request for a human decision or a question with no such marker pauses for input.
This recovery never answers on the user's behalf. It is disabled for web and MCP tasks.

## Extracted facts

A checked intermediate read bound to a file runs in a separate session. Its input contains
the local instruction, filename, user decisions and any repair reason. The planner must include
all local filters in that instruction. Earlier results, the rejected draft body and the final
answer format stay outside the lookup. The file reader has no calculator, web or external tools.
The final step receives the goal and committed evidence.

The Responses adapter requests a strict `document_facts` object. A successful response contains
`facts`, empty `question` and `conflict` strings and `needsLookup: false`. A blocked read returns
no facts and supplies a question or conflict. Local providers use the same instructions and host
validation. Older one-field responses such as `{"facts":["Pine | sealed | 47"]}` remain readable.

The host verifies each passage against a unique observed read of that input. It saves the
verbatim lines as the step result and assigns stable identifiers such as `F1.1`, meaning
the first fact from step one. Inspect these under `Facts` in `task evidence NAME`.
An unknown, duplicate or ambiguous quote invalidates the extraction. Previously saved plans
and claim envelopes remain supported.

## Local arithmetic

A checked plan can run a standalone calculation after its operands have been committed.
For example, use the following plan for a pair of rows ending in `| 47` and `| 68`.

```text
[file:west.txt] Extract the sealed row.
[file:east.txt] Extract the sealed row.
[calc:add F1.1 F2.1]
Report the total and quote both rows.
```

Use `add`, `subtract`, `multiply` or `divide` with two earlier facts. Each input must be
a signed decimal with a point or an integer, alone or in the last pipe-delimited field,
with up to 28 digits. The shared decimal calculator records the equation, references and
result. The result is itself a fact (`F3.1` above). Inspect the operation and operand order
when reviewing a plan. The host cannot infer whether a selected row or operation is appropriate.

Each calculation consumes one task tool slot and no model request. The final synthesis
still needs its own request. Missing facts, ambiguous formats, overflow, zero divisors
and exhausted tool budgets stop for review. Edit the remaining plan to recover.

### Measure labels

Before a local calculation, the host checks the document excerpt behind each operand.
For rows shaped like `Plum | delivered units | 27`, an exact mention of `delivered units`
in the goal restricts that input to a matching full row. Selecting `returned units` instead
pauses the task before consuming a calculator slot. Edit the pending formula to use the
correct fact ID. Labels are matched as whole phrases without regard to case.

This check cannot interpret synonyms or negation, or decide between several requested
measures. When no label in the excerpt matches, the existing number and citation checks
still apply. Inspect the selected rows when reviewing a calculation.

### Calculation citations

When reporting a local formula result, include the exact saved input rows in the answer
and cite them individually. For chained calculations, trace the operands back to the original
document facts. Two facts from a single read share a source ID, so the host also matches
their exact quotes. A mismatch stops the task for review without spending a model request
to rewrite the conclusion. Check the equation and selected rows before resuming.
This check establishes consistency. A consistently quoted but irrelevant row can still
produce an incorrect answer.

A final claim can use the saved calculator source ID (`S3.1`) or its fact ID (`F3.1`).
If no calculator ran in the final step, `calculator` also resolves to a single saved
calculation with the exact quoted value. The host checks both the saved fact and the
calculator observation. Two calculations with the same result require an explicit ID.
An unknown ID or a partial value cannot fall back to a numeric guess. The same input
citation checks apply to every form.

## Answers from saved facts

A checked final step can return a template with references to saved facts.

```json
{"template":"Total: {F3.1}\n{F1.1}\n{F2.1}","fulfilled":true}
```

The host inserts the exact passages and builds citations in one pass. The model can choose
the wording around each insertion without copying rows into a separate claim list.
Unknown references, malformed placeholders and digits in the surrounding text invalidate
the template. The host still checks every required file and the result of a calculation
immediately before synthesis. A template cannot establish the truth of surrounding prose.
Tasks needing other formats or user decisions can use the regular claims envelope.

### PDF attachment handles

With multiple attachments, `pdf_search` and `pdf_read_page` use the original attachment
number, for example `file2` for a PDF following a text file. The tool lists eligible handles,
names, page counts and unique current signed labels. Independent reads can share one turn.
Missing or unlisted handles fail without reading the active file. A single local PDF still
works without a handle. The run shares one PDF excerpt budget across all files.

### Current signed PDF pages

To request a version explicitly, ask for "the exact record from credit.pdf using the current signed page".
The local text reader looks for a standalone label such as `Current - signed` in the first three
nonempty lines. A conflicting archive label or multiple matching pages prevents automatic selection.
English and Russian labels are supported. A label expresses the document's own status. This check
does not authenticate a signature, infer dates or verify an external revision history.

Single checks these named exact records against a successful page read and can request one repair.
For checked tasks, an explicit current signed page requirement applies to the cited PDFs.
The host checks the actual page before committing a lookup and again during synthesis.
Use a separate request for an archive comparison.

### Record boundaries

For requests such as `the exact record from credit.pdf`, quote one whole line read with
`pdf_read_page`. A search snippet alone is insufficient. Search still ignores line breaks
and reports offsets in the same character space as page reads. For an exact spreadsheet
record, read the cell that holds the record with `table_read`. Neither a substring nor
text joined across cells qualifies. Use a smaller range when the saved excerpt cuts off
the table. The checks establish record boundaries. Relevance still needs a separate check.

### Document citations in final claims

The `source` field of a final claim may point to a saved fact, for example `F1.2`. Quote the
whole saved passage exactly. The host resolves it to the observation that produced the fact,
which might be `S1.1` when a single read supplied several rows. A filename or reader tool name
can also identify a unique saved passage. Ambiguous matches, invented IDs and mismatched
quotes remain unresolved. The host still checks document coverage and entity identity.

## Decisions from multiple sources

For a nonnumeric conclusion followed by exact supporting rows, the final step can return

```json
{"decision":"Result: yes","support":["F1.1","F2.1"],"fulfilled":true}
```

The host appends the two saved rows in order. Each observation supports the decision separately.
The validator rejects repeated sources, missing files, invented IDs and numeric decisions.
Use the calculation template for numbers. Source matching cannot prove that the conclusion
follows logically from the observations.

### Matching names across files

For a checked question asking which entity meets the criteria and requesting its name, the host
checks the first answer line against the cited rows. For example, `Palm | available | Heath` and
`Bud | certified | Heath` support Heath. Pairing the first row with `Vine | certified | Lake`
fails, even if both quotations came from the correct files. One repair is possible within the
existing budget. An unresolved mismatch goes to review.

The check recognizes common English and Russian question and name words. Give the name alone
or use a result or answer prefix. With at least two required files, the host handles two layouts.

- For pipe or tab-separated records, put a header on the first line. Use a single `Name` or
  `Supplier name` column, or a Russian label such as `Название компании`. The column may move
  between files. Cite full data rows. Once a name header appears, every cited file needs one
  unambiguous name column and each cited row must have the same width as its header.
- Without those headers, three-field pipe records still require the same first or last field
  across files.

The comparison ignores case and trims outer whitespace. It checks identity only. It cannot
resolve aliases, parse quoted delimiters or decide whether a status meets the requested
conditions. Free-form questions retain the existing citation checks.

### Targeted recovery

Single, Workflow and Team check explicit record, result and calculator requirements.
A failed check identifies the next action. For example, a spreadsheet group label requires
a direct cell read, while an invalid result field only needs reformatting. The correction
uses the existing turn budget and read-only tools. A previous evidence repair consumes this
opportunity. A reviewer correction must also pass the checks before publication.

A failed run carries the usage of completed model responses, including review calls. The pilot
marks usage incomplete when a response omits tokens or the request and response counts differ.
Checked tasks retain their own step validation and repair limits.

### Checking a labelled result

An explicit template such as `Result: <answer>` enables a separate first-line check in chat
and checked tasks. An integer must be an integer without additional text. A yes/no field
must contain one of the requested choices. A requested name must be a whole field in each
delimited supporting record. Copying an entire row into the result is rejected. For a three-line
request, the other two lines must match the verified records in the requested order.

Checked tasks can also [verify a direct equality decision](checked-documents.md) against two
coded records. Other yes/no questions still depend on the reasoning in the answer.
Free-form responses do not need this template.

### Requested calculator evidence

For an explicit instruction such as "use the calculator", Single verifies a numeric first-line
answer against a successful calculation. If two requested records each end with a decimal field
separated by a pipe or tab, the answer must follow from both cited inputs.
For multiple operations, a later call may use an earlier result derived from those inputs.
The check
does not infer the intended operator. Single can retry once within the existing budget. A checked
task must cite the matching calculator observation. A conditional instruction for arithmetic
does not require a tool call for a name or yes/no answer.

### Checking the subject before calculation

For checked two-file plans with two reads, a calculation and a final answer, the planner
checks for one subject named twice in the first line of the goal. For example, “Maya's credit”
and “paid to Maya” require both read instructions to mention Maya. A missing name triggers
the existing bounded plan correction before either branch starts. This rule recognizes simple
capitalized names after for, to, from or для and English possessives. It leaves comparisons
between different subjects alone. The bound reader still receives only its own instruction.

For records shaped like `code | subject | measure | amount`, the host can stop a wrong-subject
selection before calling the calculator. Suppose the goal names Maya, the payment row is for
Maya and the selected credit is for Ivo. If the same read also contains Maya's credit for the
same measure, the host can [retry that read](checked-documents.md) once before committing
the wrong operand. Repeated failures or insufficient budget require review.
The host leaves explicit cross-subject comparisons alone when both subjects appear in the goal.
This narrow check does not resolve aliases, arbitrary column layouts or missing rows.

### Combining local comparisons

For a new checked plan made entirely of bound local reads followed by a comparison and an answer,
the host can combine the last two instructions. It preserves the read numbers, parallel markers
and both instructions. It keeps separate steps for web or connector tasks, replans with committed
results, and combined instructions longer than the step limit.

### Recovering literal rows

If a fulfilled template contains a nonnumeric decision followed by two or more copied
rows, the host can restore their citations without another model call. Every row must
match exactly one saved fact and each fact must come from a different document observation.
The same source coverage and calculation checks still apply. The host rejects ambiguous
matches, altered rows and repeated observations. A template with braces still goes through
the placeholder parser. Inspect `RecoveredRows` on the final evidence to spot local recovery.

A literal `Result: 137` followed by two exact input records can also be recovered when the
immediately preceding local formula produced exactly `137`. The host checks both input IDs,
requires two separate document observations and rebuilds the template with the three references.
A changed number, added unit, ambiguous quote or unrelated row cannot trigger this shortcut.
The normal checks on sources, quantities and formula inputs still run.

## Failure diagnostics

After an exception, `task stats NAME` exposes `failure` with phase, step, last request when
available, error category and unresolved checkpoint count. A failed parallel lookup identifies
its own branch. SealBot shows the phase and category. Retrying clears this diagnostic.
The diagnostic omits filenames, checkpoint text, exception messages and document contents.
The task database and private pilot reports still contain task content.

## Typed plans

The planning client requests Structured Outputs with four step types. A `read` selects one
approved file, `research` handles other intermediate work, `calculate` combines two saved
facts and `answer` ends the plan. For example, a parallel checked task can return

```json
{
  "steps": [
    {"kind":"read","file":"west.txt","instruction":"Extract delivered units","parallel":false},
    {"kind":"read","file":"east.txt","instruction":"Extract the unit price","parallel":true},
    {"kind":"calculate","operation":"multiply","left":"F1.1","right":"F2.1"},
    {"kind":"answer","instruction":"Report the total and quote both input rows"}
  ]
}
```

The schema limits each operand to fact IDs from `F1.1` through `F6.8`. In an eight-step plan,
step six is the latest possible input because the calculation and final answer follow it.
During validation a read can supply up to eight facts, a calculation supplies one, and
a research step supplies none. Replanning uses only the actual facts of completed steps.
A missing row still stops execution for review. `formula_left` or `formula_right` identifies
an invalid ID and `formula_reference` identifies an unavailable fact.

The host checks field names, allowed files, concurrency and references, then converts the
steps to the same editable plan used by SealBot, CLI and saved jobs. Existing string plans
remain readable. A structurally valid plan can still choose the wrong operation or inputs.

## Plan recovery

The planner requests a single final message with a strict JSON object. The adapter joins text
blocks within that message in order, preserving splits inside a JSON string. With the Responses
provider it can skip preceding messages explicitly marked `commentary` when the last message
is marked `final_answer`. Multiple unmarked messages or competing final answers yield
`plan_messages` and never execute directly. The same one-repair budget applies to ambiguous
multi-message replies. For ambiguous output or JSON errors the timeline records message and
content block counts without saving the text.

The host checks the full plan, including the step
count, file bindings and dependency markers. A leading byte order mark, a single plain or
JSON Markdown fence and trailing commas can be handled locally. The parser never searches
through surrounding prose for an executable plan. It rejects comments, concatenated objects
and truncated output. For `plan_json` failures the timeline can include the zero-based line
and UTF-8 byte offset within that line after trimming and removing the outer fence.
A checked task can spend one additional planning request on malformed JSON-shaped plans within
its existing task budget. The planner receives the original input and format instructions.
The correction includes a rule code without the rejected text. Inspect `timeline[].plan_issue`
in `task stats NAME` for the failed rule and one-based step when available. For example,
`formula_syntax` indicates malformed editor syntax, `formula_operation` flags an unsupported
typed calculation and `formula_reference` indicates an unavailable input. File binding, plan shape, step limits and parallel group errors have separate codes.
Both rejected responses count as rejections even if only one repair is allowed.
A second invalid response stops the run.
Provider exceptions, tool calls and plain text refusals do not trigger this correction.

## Step documents

Use the approved filename to bind a lookup in the plan editor or `task edit`. The planner can
also generate these bindings. A bound step exposes only that attachment to file tools. The goal,
previous findings and any separately selected knowledge remain available. Bindings survive edits
to other steps, restarts and scheduled copies. The host rejects unknown filenames.

```text
[file:west.txt] Find the confirmed venue.
+ [file:east.txt] Find the confirmed venue.
Compare the two records and quote both lines.
```

An unbound step naming exactly one approved file starts on it and can switch files.
A step naming several files can use all of them. Use `+ ` only in a parallel plan.

### Document coverage

With validation on, a bound step must cite its assigned input. The final answer must cite
each bound file and each exact filename mentioned in the goal. Mention only required files
in the goal. Background attachments can stay unmentioned. Each claim must match an observed
quote. Reading a second file without citing it, or repeating a quote from the first file,
cannot satisfy both requirements. A missing citation triggers the normal bounded repair path.
The check establishes source coverage, not the meaning of the quote or the correctness of a join.

## Parallel research

Use `--parallel --plan-only` or select **Run independent steps together** and review the plan.
In the plan editor, a leading `+ ` groups a step with the preceding one. For example, enter these lines.

```text
Read the January sales table.
+ Read the supplier memo.
+ Look up returns in the ledger.
Compare the three results and write a report.
```

SealBot displays `1 + 2 + 3 → 4`. The first and final steps cannot start with a plus sign.
Microsoft Agent Framework Workflows coordinates each group and the join. A group runs in batches
of up to `SimpleAgent__Tasks__MaxParallelism` workers (default 3, range 1–8). Each gets a share
of the remaining tool budget. The lower of `Tasks__MaxTools` and `AgentPolicies__MaxToolCalls`
applies across the entire task, including resumes. Host and task token caps also apply cumulatively. Requests share a synchronized counter. In-flight replies can cross
the reported token budget. Completed branches are checkpointed independently, then processed in plan
order. Editing, replanning or answering a blocking question may invalidate pending work.
MCP-enabled tasks stay sequential. Ordinary tasks remain sequential unless explicitly enabled.

## Codex task ownership

Task snapshot format 2 persists RequiresTurnReview even when false. Readers still accept format 1,
which omitted false values. Rewriting a task with a policy upgrades the snapshot. Older clients
cannot open upgraded snapshots. Back up the database before downgrading.

Codex tasks store a hash of the verified account. Resume, retry and replan require the original
account and model. The worker checks sign-in before claiming a matching run. Other accounts leave
the schedule and its reservation untouched. Restart the worker after switching accounts.

For a task created before 3.1.6, review its contents locally and verify the selected ChatGPT account.
Only if the task belongs to that account, select its original model and run
`SimpleAgent chatgpt task bind-account NAME --confirm`. This binds the task once without executing it.
Old scheduled snapshots remain blocked. Review the bound template and replace its schedule explicitly.

## Task execution components

`WorkEngine` coordinates task state and checkpoints. `WorkStepRunner` creates an isolated session
through the host factory and selects the inputs for each branch. `WorkPromptBuilder` assembles the
step instructions and committed evidence. `WorkExecutionPolicy` combines host and saved restrictions,
and `WorkBudget` derives the remaining allowance from the latest persisted usage.

`WorkPlanCodec` decodes the wire format into typed steps. `WorkPlanStep` validates the resulting
instructions and binds expressions to approved reads. `IWorkResources` isolates file verification,
profile lookups and MCP sessions from execution. The stored editor and checkpoint formats are unchanged.

## Schedule worker

The CLI hosts a separate .NET BackgroundService that can run with SealBot closed. Create a paused
plan with `--plan-only`, inspect every step and then explicitly schedule it. Starting the worker can
make paid calls. These example commands assume the published CLI is on PATH.

```powershell
SimpleAgent task show sales
SimpleAgent task schedule sales 2027-01-04T08:00Z weekly 5
SimpleAgent task schedules
SimpleAgent task worker
```

Use a UTC minute, `once`, `daily` or `weekly`, and priority 0–9 (highest first). Scheduling an
existing name replaces its future trigger. The worker polls every 15 seconds and logs notifications to
its console. A closed console does not interrupt execution or settlement. Stop with Ctrl+C. To run after reboot, configure your OS scheduler to start the published
executable with arguments `task worker` as the same user with the same environment. No system service
or startup entry is installed automatically. A missed series produces one catch-up run. The next
occurrence keeps the UTC cadence. Local wall time can change with daylight saving.

The schedule freezes the pending plan, approved inputs, profile excerpts, skill and permissions.
Current host restrictions can tighten these permissions. A more permissive worker cannot widen them.
Schedules made before 3.1.7 have no permission snapshot and stay pending. Run `task replan NAME`
with the intended restrictions, review the plan and explicitly replace the schedule.
Each run creates a separate task with fresh counters. An interrupted run stays available for manual
review and resume. A pending question or approval still needs the user. Use `task unschedule sales`
to stop future runs. Editing or cancelling the template or a copy does not remove a trigger.

A worker requiring workflow mode leaves adaptive schedules pending. The same applies to a plan
requiring file reads or MCP when the worker forbids that resource. A worker also skips MCP plans
when its task connector configuration is absent or has a different fingerprint. The due time stays unchanged
until a compatible worker claims the plan. Other eligible plans can run in the meantime.

If a saved task cannot be decoded or its state contradicts its plan, task lists show the other tasks and report the unreadable name.
The original row stays in SQLite. Opening or running it fails until the saved data is repaired.

Workers skip damaged schedule rows and continue in priority order. The dashboard and
`task schedules` report unreadable names. The CLI keeps the readable JSON array on stdout and
writes warnings to stderr. Replace the schedule from a reviewed plan or use `task unschedule NAME`.

Before dispatch, SQLite reserves the entire per-run request limit against the worker's UTC day and
month of dispatch. Database version 3 guards new reservation dates and counts on insert and update.
If a stored date or an applicable count is invalid, dispatch stops before advancing the trigger.
Database version 4 requires text names on task and schedule writes. Listings identify older rows
without a usable name by their SQLite row number. Existing rows remain available for inspection. Unused requests return at settlement. A crash retains the reservation. The
settings are `SimpleAgent__Tasks__DailyRequests` (100) and `SimpleAgent__Tasks__MonthlyRequests`
(1000). They exclude manual starts and resumes, and do not limit provider fees in dollars.

### Worker restart rehearsal

Run this offline check with a fresh directory. It uses a local model fixture and its own
SQLite database. The test leaves the database in the selected directory for inspection.

```powershell
dotnet run --project build/AutonomousPilot -c Release -- --check-restart obj/restart-check
```

A child process dispatches a one-time schedule and exits during its second model request.
A fresh host must find one interrupted run, keep the first result and the original reservation,
and leave the consumed trigger inactive. A second, lower priority schedule must run exactly once.
The test then explicitly resumes the interrupted copy. Only its final step may run. Both templates
remain paused and the interrupted request stays in the timeline with unknown token usage.

The [guest reboot workflow](../.github/workflows/reboot.yml) runs the same check across two Linux
boots in QEMU. The guest has no network adapter. Its startup script mounts a temporary task disk
and starts the recovery check automatically after reboot. The check requires a different kernel
boot ID and the original SQLite database. This covers a clean guest reboot following worker loss.
It does not test sudden power loss or install a startup entry on the user's machine. Production
startup still depends on the deployment scheduler.

## Agent dashboard

Open the checklist next to **Trace** to reach **Tasks**. Select a reviewed, unexecuted plan and
switch to **Automations**. Enter the first UTC run, frequency and priority. Confirming authorizes
future model calls by the [separate worker](#schedule-worker). SealBot does not install or start it.

![Planning repeat runs in SealBot with illustrative data](sealbot-automations.png)

**Approvals** lists live requests from the desktop and the worker. Use **Refresh** to see changes
from another process. **Knowledge** and **Skills** show saved library selections. **Connectors**
opens chat connection settings. The task MCP allowlist is configured separately. **Usage** combines
manual and scheduled tasks. Open a row for per-request timing. **Back to chat** leaves active runs alone.

![Reviewing a simulated external tool call](sealbot-approvals.png)

![Example request counts and partial cost estimates](sealbot-usage.png)

### Older turn limits

Unversioned tasks whose policy predates MaxTurns can be inspected. Resume and scheduling are blocked.
After checking current limits, explicitly replan the task and review its new plan before execution.
Old schedules with incomplete policies must be recreated. Versioned records still require all limits.

Opening a task database from an unsupported newer schema stops before any table changes.
Use the matching application version or restore a compatible backup.

On import, unversioned tasks retain charges from before their first logged request in PriorRequests and PriorTokens.
Versioned snapshots must reconcile these counters with the timeline. A missing baseline means zero.
A versioned history with unexplained gaps requires recovery from an intact backup.

For table reads, only whole cells visible inside the retained JSON excerpt can support a quote.
A partial last cell is discarded. Older clipped observations with no recorded cells remain readable.
