# Deep Research

[SealBot](sealbot.md) · [Saved tasks](autonomous-tasks.md) · [Research workspace](workspace.md)

An investigation is a saved task with a goal and a research brief. Describe the scope,
completion criteria and expected report. The initial plan pauses for approval. Ordinary tasks
keep their previous behavior. Deep Research uses checked steps and cannot be scheduled.

## Questions and dependencies

The planner receives the brief and available inputs. A valid plan contains distinct questions
and a separate final report within the existing eight-step limit. Review or edit it before
resuming. When parallel execution is enabled, prefix an independent sibling with `+ ` in
the editor. A subsequent unmarked question depends on every step of the preceding groups.
The final report always follows all investigation steps.

## SealBot inputs

Open **Tasks**, create a task and select **Deep Research**. Choose an optional project from
the active history account. Review up to four previously matched quotations and optionally
the project memory. These are historical leads. They cannot establish a fresh claim by themselves.
The approved text is frozen in the task and can be sent again on resume, even after project deletion.

Choose an indexed library to rank files locally against the goal. The confirmation shows the exact
files the agent can read in full. At most eight files, including regular attachments, can be bound.
Each must fit the 4 MiB task limit. Changed files fail verification. Background steps search
the frozen selection and cannot discover new paths. Web access is a separate choice.

## Parallel research

Independent questions run in fresh sessions under one task budget. Only earlier groups supply
results to a question, including when a group is split into batches or resumed serially.
The runner divides available tool calls across simultaneous workers and commits results in plan
order. MCP tasks run sequentially. In-flight model calls may finish after a pause request.

## Evidence

The ledger groups identical claims against the same source, preserving all contributing steps.
Tool and document quotes must match recorded output. Provider web citations are links only.
Reported conflicts and different values for a common `field: value` label are flagged for comparison.
Different dates or scopes can explain a discrepancy. The flag is a heuristic, not a verdict.

## Coverage

Coverage counts accepted questions with a locally matched quotation and no unresolved lookup,
decision or declared conflict. Unstarted steps stay pending. Rejected answers show up as gaps.
The planner and subsequent steps receive this assessment alongside assumptions and open decisions.
Coverage measures evidence availability. It cannot certify the truth of a claim.

## Adaptive checks

Before writing the report, the host may insert one targeted cross-check per uncovered question
or one comparison of disputed values. It preserves accepted answers, the final instruction,
approved inputs and permissions. It never follows up its own follow-up. At least three requests
must remain for a check, review and report. Model-proposed changes after validation conflicts
pause for human review, including unchanged proposals. Prior replans count against the automatic
allowance. Explicit manual replanning still requires approval and uses the same lifetime budget.

## Independent evidence review

Before synthesis a separate, tool-free request to the same configured model checks the goal,
criteria, original observations, assumptions and unresolved issues. The response is charged to
the saved task. A negative or malformed assessment blocks synthesis. Inspect the reasons and
edit or replan before resuming. An accepted assessment survives a pause. Changing the plan or
answering a question invalidates it. The review cannot grant permissions or bypass local checks.

## Report

The final model call receives the review and the verified history. It writes the requested
summary, comparison, recommendations and limitations. Local validation still checks quotations,
numeric support and required documents. SealBot and Markdown export append the same claim index
from observed source IDs, tool names, origins and literal excerpts. Search leads, assumptions,
coverage and review notes are labeled separately. The underlying accepted answer stays unchanged.
The export contains excerpts and may be sensitive. Choose a new local `.md` file.

## Limits

The original request, tool, token and active-time limits apply across retries and restarts.
An optional USD ceiling requires both model prices. It reduces the token allowance using the
higher rate. This bounds when another call can start. The last response can overshoot and
external service charges are excluded. It is not a provider billing guarantee.
