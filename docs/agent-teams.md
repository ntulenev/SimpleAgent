# Specialist teams

[Deep Research](deep-research.md) · [Research quality](research-quality.md)

The supervisor owns one task. Each assignment identifies a worker by its one-based position
within the reviewed plan, names a role and lists earlier dependencies. Accepted results reference
the original evidence IDs. Workers cannot create another supervisor or delegate recursively.

## Using SealBot

Open **Agent dashboard → New task → Deep Research** and enable **Use a specialist team**.
Choose the allowed inputs and prepare the plan. If API overrides are configured, SealBot
asks for approval before sending the brief. In **Team**, inspect the instructions,
dependencies and model routes before **Approve and run**. Use **Plan** to change pending steps.
Follow tool names and charged attempts in **Team** and check quotations in **Evidence**.
The dashboard includes control roles and the current assignments. **Timeline** retains earlier
attempts across edits. Local formula steps use the host calculator without a model request.
Legacy checkpoints may show counts without tool names.

```mermaid
flowchart TD
    Plan[Planner] --> Human{Review plan}
    Human -->|Edit| Human
    Human -->|Approve| S[Local supervisor]
    S --> A[Isolated workers]
    A -->|Checked findings| B[(Task workspace)]
    B --> V[Verifier]
    V -->|Supported| W[Writer]
    W --> C[Critic]
    C -->|Accepted| R[Report and citations]
    V -->|Gap| H[Human review]
    C -->|Unresolved| H
```

## Roles

The supervisor dispatches work locally. The planner, verifier, writer and critic have no tools.
Researchers use approved library passages and math. Document analysts read one bound file,
data analysts check calculations and web researchers can use approved public sources.
The registry defines a ceiling. A role cannot grant access beyond the task policy.

## Delegation

Set `ResearchBrief.Team = true` in a hosted Deep Research task. Inspect `WorkItem.Assignments`
before approving. Editing or extending a plan recomputes roles and dependencies. Bound reads select
the document analyst. Checked formulas execute locally. Prefix a research instruction with
`[data] ` for math or `[web] ` for public research with web enabled. Unmarked questions go to
the researcher. The writer depends on every investigation. A separate verifier checks the evidence
before synthesis and the critic checks the resulting draft. Every model attempt records its role.

## Context boundaries

Every step starts a fresh session. Local investigators receive the goal, constraints, user decisions
and preceding dependency groups. Only the researcher receives the library. Only a bound document reader
receives an ordinary attachment. Public workers get the approved step text, without the goal, project notes,
decisions, drafts or prior findings. Inspect public instructions for sensitive text before approval.
The writer and reviewers can read the brief and committed evidence. Specialist sessions omit skills.
Only the local researcher can use explicitly enabled task connectors.

## Shared workspace

`WorkItem.AgentResults` projects committed answers and their original claim references from the
task snapshot. Resolve each reference against `WorkItem.Evidence` to inspect quotes, file reads
and calculated facts. Subsequent steps see only their permitted dependency groups. Rejected drafts
and parallel buffers stay outside the workspace. Markdown exports list each contributor and its
source IDs. This uses the existing task store and report exporter without copying attachments.

## Parallel work and recovery

Enable `WorkSetup.Parallel` and prefix independent siblings with `+ ` in the reviewed plan.
For example, `Read rates`, `+ [data] Check totals`, `Explain` joins two branches before the writer.
`ResearchBrief.MaxWorkers` can lower host parallelism. A value of one serializes execution while
preserving visibility boundaries. The scheduler accounts for remaining requests and splits tool
allowance. Completed branches are checkpointed in step order. After cancellation or restart,
the supervisor validates saved drafts before publishing them and skips already buffered work.

## API model routing

The API host can override individual models before creating a team. For example, set
`SimpleAgent__Team__Routes__Writer__Model` to an available model ID. By default a role uses
the original provider. To select a compatible provider, set that role's `ChatEndpoint` and
its own `ChatApiKey` alongside `Model`. The usual HTTPS and loopback rules apply. Trust the
destination with that role's inputs, including the brief for the planner and accepted evidence
for the writer. Host configuration is the only source of routes.

The task pins role, provider and model without credentials. A changed mapping blocks resumption.
Demo, subscription and ordinary tasks stay on their primary client. Mixed-model research reports
unknown costs for overridden requests and disallows a single-model USD ceiling. Request, token
and tool accounting stays shared.

## Budgets and approval

The task's existing request, token, tool and elapsed-time limits remain authoritative. Within them,
`AgentRequests` (default 8), `AgentTools` (default 12) and `AgentTokens` (default remaining task tokens)
limit each worker position. Planner, verifier and critic each have their own cumulative allowance.
Edits and restarts retain previous charges. Investigation calls reserve space for review, writing
and critique. Token usage is reported after a response. An overrun is charged and stops publication.

A team using MCP runs serially. Only the researcher receives enabled, non-destructive functions.
Each invocation requires an individual human decision through the existing approval channel.
Ordinary questions still pause for a user reply. No team worker receives a report-writing tool.

## Offline evaluation

Compare identical scripted responses through ordinary Deep Research and a team. Both modes use
one calculator call. The fixture charges $1 per million input tokens and $2 per million output tokens.

| Scenario | Outcome in each mode | Model calls | Tokens | Estimated USD |
| --- | --- | ---: | ---: | ---: |
| Supported result | Published | 6 | 42 | 0.000054 |
| Unsupported finding | Held before writing | 4 | 28 | 0.000036 |
| Rejected report | Held after critique | 6 | 42 | 0.000054 |

Run `dotnet test tests/SimpleAgent.Tests -c Release --filter FullyQualifiedName~AgentTeamEvaluationTests --logger "console;verbosity=detailed"`
to see observed active elapsed time for each pair. The fixtures exercise routing and review behavior.
They do not estimate live latency, provider prices or a quality improvement on real questions.
`WorkItem.Metrics` also reports coverage and preserves unknown usage instead of treating it as zero.

## Compatibility

This feature is separate from the interactive [Team review](team-review.md) mode.
Single remains the default. Existing tasks keep their saved behavior.
