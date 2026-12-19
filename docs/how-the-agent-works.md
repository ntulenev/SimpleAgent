# How SimpleAgent works

[README](../Readme.md) · [Agent loop](#the-research-loop) · [Context](#what-the-model-remembers) ·
[Token management](#token-management) · [Human decisions](#human-in-the-loop) · [Recovery](#what-survives-a-restart)

A **turn** is one request to the model. A **run** starts with a question and may take several turns.
A **saved task** can span many runs and process restarts. These boundaries explain why reopening a chat,
resuming a task and retrying a model request have different effects.

## What you can do

| Goal | Entry point | What the agent uses |
| --- | --- | --- |
| Research a question | CLI `ask` or SealBot chat | Web search, page and document readers, source links and local calculations |
| Check a dataset | Attach files and ask for a comparison | [Table queries and joins](tool-reference.md#table-joins), spreadsheet inspection and [document tools](tool-reference.md) |
| Work with your own material | Select a [library](library.md), [skill](skills.md) or [memory profile](memory.md) | Matching passages, selected instructions or saved notes |
| Extend the tool set | Connect an [MCP server](mcp.md) | Named external functions subject to permissions and approval |
| Plan work | CLI `plan` | A planning session with a todo list that produces steps for you to follow |
| Delegate multi-step work | CLI `task start` or SealBot Tasks | A saved plan, step results, evidence, decisions and a shared budget |
| Inspect an answer | SealBot Activity and Trace, CLI recording or [evaluation](evaluation.md) | Model usage, tool outcomes, sources and offline replay |

The CLI and SealBot use the same host. The host supplies the provider, tools, storage and policies.
The [architecture guide](architecture.md) maps these responsibilities to projects.

## The research loop

Research uses a **bounded tool-calling loop**. The model chooses an action, the host checks and runs it,
then the model sees the result and can adjust its next action. This is the action and observation pattern
often called ReAct. The trace shows requests, calls and results. It does not expose private model reasoning.

```mermaid
flowchart TD
    Q[Route the question] --> B{Budget left?}
    B -->|No| X[Stop at limit]
    B -->|Yes| M[Fit context and call model]
    M --> U[Record usage and searches]
    U --> D{Tool calls?}
    D -->|Yes| P[Check policy and consent]
    P --> T[Return tool results or errors]
    T --> B
    D -->|No| V[Check draft]
    V -->|Accepted| A[Answer with sources]
    V -->|Repair| B
    V -->|Rejected| F[Report failed check]
```

[ResearchRunner](../src/SimpleAgent.Logic/ResearchRunner.cs) starts a Microsoft Agent Framework
`HarnessAgent`. [RunContext](../src/SimpleAgent.Logic/RunContext.cs) prepares the permitted tools
for each turn. [RunChatClient](../src/SimpleAgent.Logic/RunChatClient.cs) translates between
the framework and the agent's typed calls. A single model response can request several tools.
The framework invokes them sequentially. Results stay paired with the original call IDs.
Provider-hosted web search happens inside the provider request.

Try the [offline demo](agent-framework.md) from the repository root with .NET 10.

```powershell
dotnet run --project src/SimpleAgent -c Release -- demo --plain
```

The first recorded response records a hosted search and asks the local calculator for two sets of 12 prints.
The [replay handler](../src/SimpleAgent/Demo/ReplayHandler.cs) checks the previous response ID,
the call ID and the result `24` before returning the second response. This exercises the real loop
without credentials or a live model. The replay shows two model turns and one local call.
Its fixtures omit token counts, so the trace shows unreported usage.

### How the mode changes the loop

| Mode | Behavior |
| --- | --- |
| **Single** | The default worker can use the full turn allowance. Applicable report and answer checks still run. |
| **Auto** | A [local router](routing.md) uses the question, attachment metadata and available capabilities. Routing costs no model turn. |
| **Workflow** | A [workflow graph](workflows.md) checks for evidence. A file question needs a successful document operation with output. If evidence is missing, the worker can try once more within budget. |
| **Team** | One turn is reserved for a [reviewer](team-review.md) using the same model in a fresh session without tools. An uncertain verdict can trigger one read-only repair and a recheck if new evidence and budget remain. |

During an evidence repair, the host removes external functions, report writing and clarification
from the available tools. The repair uses the remaining budget.

For example, a calculator can confirm that two numbers add up. Workflow also checks that the worker
read the attached file. Neither check establishes that it chose the right column. Team passes the
question, draft and selected evidence to a second session. Its handoff has a separate limit of 32,768
UTF-16 code units, so the reviewer can miss a relevant row.

## What the model remembers

[ResearchContextProvider](../src/SimpleAgent.OpenAI/Context/ResearchContextProvider.cs) builds instructions,
messages and the available tools for each turn. The first request can include matching memory notes,
library passages, skill instructions and restored chat text. A follow-up inside the loop carries tool
results or guidance for a retry. The provider determines how previous messages are available.

| Path | How the next request continues |
| --- | --- |
| Responses with stored state | Send the previous response ID and new input. The client cannot inspect or evict hidden provider history. |
| Chat Completions or Codex without persistence | [LocalChatHistory](../src/SimpleAgent.OpenAI/Context/LocalChatHistory.cs) restores an in-memory snapshot, appends the new messages and sends the retained history. The continuation belongs to that session. |
| Codex with a named session or checkpoint | The host selects persistent continuation. As with other provider state, a local estimate covers only what the client sees. |
| Reopened SealBot chat | Start with a bounded text reconstruction of saved exchanges. Recover available attachment copies separately. |

In Team mode a follow-up continues from the worker. If the displayed answer changed during review,
SealBot also includes that answer as assistant context.

### How text gets shorter

**During research**, [ResearchWindow](../src/SimpleAgent.OpenAI/Context/ResearchWindow.cs) uses two
local operations. Neither calls a model to write a summary.

1. An oversized tool result becomes a marked excerpt. It keeps the beginning, a middle passage selected
   by overlap with the question, and the end. The call ID and original execution stay intact. The model
   may miss a row or receive an incomplete JSON fragment. Narrow the query when exact records matter.
2. If the local request still exceeds its window, remove complete older questions and their exchanges
   first. Then drop the oldest assistant exchanges for the current goal, including their tool results
   and images. Keep the current question, its guidance and the latest exchange together. If those
   still do not fit, fail before sending the request.

**When reopening a chat**, [SavedChat](../src/SealBot/History/SavedChat.cs) works in characters.
By default it starts with up to 12 question and answer pairs within a 12,000-character allowance, clipping
long fields to fit. If older pairs would be left out, it reserves 2,400 of those characters for
the original goal and a structured summary. Local rules select short excerpts about decisions,
constraints, reported facts and open items with turn numbers and speaker labels. Explicit factual cues
take priority over incidental numbers. Tool traces, source metadata and previous approvals stay out of
the replay. A reopened chat may remember that you asked about a PDF yet lack the
page needed to verify the answer. Reattach the file if its local copy is unavailable.

**During a long chat**, SealBot can start a fresh provider continuation using that same local extractor.
[Automatic compaction](context.md#automatic-compaction-in-sealbot) defaults to an 80% threshold.
Choose **Context** to inspect the draft and reference, pin a pair verbatim or compact manually.
Sending `/compact` also works. A compacted replay puts pinned pairs first, followed by any summary
and up to three recent unpinned exchanges. The original conversation remains available in history
when saving is enabled. The [benchmarks](context-benchmarks.md) include a case where an unmarked
detail disappears without a pin.

### Document libraries

For an [indexed library](library.md#indexed-libraries), SealBot refreshes the selected files,
ranks passages by full-text search and optional local embeddings, then verifies each chosen
excerpt against its source. Up to eight excerpts share a bounded part of the research window.
[Agentic retrieval](library.md#agentic-retrieval) can extend that initial selection during the
same question. The model chooses when to reformulate a search, read adjacent chunks, follow an
explicit reference or check a quotation. A separate local budget bounds tool attempts and
returned evidence. SealBot checks quoted markers in the final answer and displays the passages
and activity for inspection. The host can detect literal mismatches and competing field values,
but a person still decides which source applies.
The library never creates profile notes from document text.

### Long-term memory

An optional [profile](memory.md) lets a new question use notes from other conversations.
For example, “Plan a Berlin trip using trains” can retrieve a travel preference and a decision
about the departure station. The first research request can include up to four notes as untrusted
data. The model sees their categories and text. IDs, chat references and timestamps stay local.

[Ranking](../src/SimpleAgent.Hosting/Memory/MemoryRanking.cs) counts distinct shared words and
can add cosine similarity from a [local embedding service](memory.md#semantic-recall). An outage
falls back to word matches. Use **Find related** or `memory PROFILE find "query"` to try the same
ranking without calling the chat model.

## Token management

Each limit applies to a different part of the run. Environment keys below use the `SimpleAgent__`
prefix. For example, set `SimpleAgent__MaxTokens` to configure the cumulative research allowance.

| Scope | Setting and default | What happens at the limit |
| --- | --- | --- |
| One research request | `ResearchContextTokens` defaults to 32,768 with local history. Opt in for provider-held history. Minimum 2,048. | Fit visible input plus a 1,024-token output reserve. Reject a request that still cannot fit. |
| One tool result | `MaxToolResultTokens` defaults to 4,096 when a window is active. Otherwise unset. Minimum 128. | Send a marked excerpt of the text. Can also be enabled independently. |
| One research or planning run | `MaxTokens` is unset by default. | Charge reported usage after each response. Exhaustion blocks further calls that require budget. |
| One saved task | `Tasks__MaxTokens` defaults to 100,000. A lower applicable `MaxTokens` also applies. | Planning, steps, repairs and retries draw from the same saved balance. |
| CLI `plan` session | `PlanContextTokens` defaults to 32,768. Minimum 8,192. | The planning harness trims history and reserves 4,096 tokens for output. [PlanningRunner](../src/SimpleAgent.Logic/Planning/PlanningRunner.cs) restores the original goal if it fell out. |

**Before a request**, the research adapter uses `o200k_base` to count visible text, instructions, tool
names, descriptions, schemas, call arguments and results. It estimates framing overhead. Image costs,
provider tokenization and hidden state can change actual usage. The optional `MaxExternalTools`
setting limits the MCP declarations offered per turn, which can reduce schema overhead.

**After a response**, [TokenBudget](../src/SimpleAgent.Logic/Middleware/TokenBudget.cs) checks reported
usage. Negative or contradictory counts fail validation. A configured budget requires a reported total.
A run without that cap can show unreported usage. [Saved tasks](../src/SimpleAgent.Hosting/Tasks/WorkExecution.cs)
record missing usage and block further requests when they cannot account for a response.

Suppose `MaxTokens` is 10,000 and previous requests used 9,500. Another request can start. If it reports
900 tokens, the total is 10,400. A valid final answer can finish the run, but a request for another tool
call cannot proceed. The threshold cannot guarantee a bill. Shrinking context never refunds spent tokens.

`MaxTurns` defaults to six model requests and allows 1 through 20. The last worker turn must answer
without tools. The optional `AgentPolicies__MaxToolCalls` counts reported hosted searches and local
dispatch attempts, including tool errors. These limits operate independently. In SealBot Trace, compare
the **Context** estimate and removed message count when budgeting is enabled with the actual reported
usage per turn. See [context settings](context.md) and [tool policies](policies.md).

For saved tasks, optional cost estimates use `Tasks__InputUsdPerMillion` and
`Tasks__OutputUsdPerMillion`. Set both rates before creating the task. The estimate needs the input
and output counts. A provider reporting only the total can support the token budget while leaving
the price unknown. Cached pricing, discounts and tool fees are outside this calculation.

## Human in the loop

A clarification supplies missing information. An approval authorizes one operation with specific
arguments. Answering a question never grants permission to run a restricted tool.

### During an interactive run

* **Clarification** is available once while another turn remains. The model can ask a question such
  as “Which year should I compare?” through `ask_user`. [RunToolDispatcher](../src/SimpleAgent.Logic/RunToolDispatcher.cs)
  calls `IUserClarification.AskAsync`. Reply in SealBot or enable `ask --clarify` in the CLI.
  The reply becomes a tool result. Skipping in the CLI returns a tool error.
* **Approval** happens before dispatch when a tool policy or an MCP server requires review.
  The harness pauses and `RunChatClient.DecideAsync` calls `IToolApproval.ApproveAsync`.
  Inspect the tool and arguments. Type `yes` in [SealBot chat](../src/SealBot/Conversations/ChatSession.cs)
  or the [interactive CLI](../src/SimpleAgent/Terminal/ConsoleClarification.cs) to allow it once.
  With no approval channel the call is denied.

For instance, `--out summary.md` selects a report destination. With `FileWrite=RequireApproval`,
the proposed write still needs consent. A refusal returns an error to the worker without writing the
report. `Deny` removes the capability altogether. Provider-hosted search cannot pause for each search,
so `WebSearch=RequireApproval` disables hosted search. These policies govern tool dispatch. They do
not prevent the host from loading attachments you selected or starting configured MCP servers.

### After a SealBot answer

With an active profile, [local rules](../src/SimpleAgent.Hosting/Memory/MemorySuggestion.cs) can
suggest saving a short statement from your message. **Review memory** opens an editable draft.
**Dismiss** drops it. Saving a suggestion requires confirmation. A [possible conflict](memory.md#possible-contradictions)
requires a separate decision to keep both notes. Neither choice authorizes a tool call.
Temporary chats skip this step.

### During a saved task

| Trigger | What the host does | What you can do |
| --- | --- | --- |
| Plan review selected in SealBot or `task start --plan-only` | Pause before executing the plan. A revised plan can also stop for review. | Inspect or edit pending steps and resume. Completed results stay intact. |
| [Specialist team](agent-teams.md) plan is ready | Pause before delegating. | Inspect roles, routes and public instructions in **Team**. Edit the plan before approval. |
| [Deep Research](deep-research.md) starts | Pause after planning. No question has run yet. | Inspect the questions, edit pending steps and choose **Approve and run**. |
| Evidence review blocks synthesis | Save the assessment and stop before generating the report. | Inspect gaps, replan or edit remaining steps and resume. |
| A step reports a blocking question | Enter `WaitingForInput` and hold back the draft. | Use **Save answer** or `task answer NAME "reply"`. Resume separately to rerun the step with the decision. |
| A task MCP call needs consent | [WorkConsent](../src/SimpleAgent.Hosting/Tasks/WorkConsent.cs) saves the exact arguments and waits on the live attempt. | Use **Allow once** or **Deny**. In another terminal run `task approve NAME ID` or `task deny NAME ID`. |

Only eligible tools on the task's explicit MCP allowlist can reach the approval prompt.
Waiting for MCP approval consumes active task time. The decision expires with the executor.
A saved answer to a blocking question persists across restarts.

## What survives a restart

**Chat history** restores visible text and available file copies. Use [SealBot history](sealbot.md#local-chat-history)
to continue a conversation, branch from an answer or start a temporary chat. If saved input metadata
is unreadable, you can still read the messages. Automatic regeneration is blocked to avoid silently
sending a different set of inputs.

**Memory profiles** retain approved notes independently of chat history. Deleting a conversation
leaves those notes on disk. Delete the note separately to remove it from future recall.
Unapproved suggestions disappear when the chat closes.

**A [CLI checkpoint](durable-execution.md)** records provider turns, tool outcomes and decisions.
Use `--checkpoint NAME` and later `--resume NAME` with matching inputs. With `--clarify` you can
type `pause` at an approval prompt and decide on resume. The journal replays completed calls. If an
external call or report write was started but has no receipt, recovery stops. Check the destination
before trying again.

**A [saved task](autonomous-tasks.md)** uses a persistent state machine. In manual mode a planner
without tools proposes up to eight steps. Each research step starts a fresh session. The final step
receives the original goal and earlier results. The [adaptive route](routing.md#adaptive-saved-tasks)
can select checked sequential or parallel reads for two documents when the goal and budget qualify.

```mermaid
flowchart TD
    G[Saved goal and permissions] --> P[Prepare a plan]
    P -->|Review requested| R[Inspect or edit pending steps]
    P -->|Proceed| S[Run unfinished step]
    R -->|Resume| S
    S -->|Blocking question| W[Wait for input]
    W -->|Save answer| H[Paused with decision]
    H -->|Resume| S
    S -->|Draft| V{Step checks pass?}
    V -->|Yes| C[Save result and evidence]
    V -->|Repair allowed| S
    V -->|Needs review| R
    C -->|More steps| S
    C -->|Done| F[Completed and ready to export]
```

With `--validate`, the host checks reported claims against observations. For example, a quote of
**Mass 17** fails against **Mass 175 kg, row 17**. The second 17 cannot complete a truncated quantity
in the first part of the source. A failed check can allow one fresh attempt. A conflict can prompt one revised
plan for review. Rejected drafts stay outside the completed report.

Resume checks ownership, provider and model identity, file digests and applicable permissions.
The stricter saved and current restrictions apply. The defaults are 24 requests, 48 tools and
20 active minutes alongside the token budget. Retrying does not reset them. Inspect the remaining
work with `task show NAME` and the per-request timeline with `task stats NAME`.
