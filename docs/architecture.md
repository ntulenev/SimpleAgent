# Running the agent from two applications

The [CLI](../src/SimpleAgent/Program.cs) owns the terminal and command syntax. [SealBot](../src/SealBot/Conversations/ChatSession.cs) owns a conversation. Both use [AgentHost](../src/SimpleAgent.Hosting/Hosting/Composition.cs) to bind settings, register the shared model connection and select adapters. The desktop executable has no reference to the CLI.

```mermaid
flowchart TD
    CLI[CLI or GAIA] --> Host[Shared host]
    WPF[SealBot] --> Host
    Host --> Runner[Agent runner]
    Runner --> Harness[HarnessAgent and AgentSession]
    Harness --> Agent[OpenTelemetryAgent and ChatClientAgent]
    Harness --> Recovery[Loop evaluator]
    Recovery -->|Resume after a typed retry| Agent
    Agent --> Loop[FunctionInvokingChatClient]
    Loop --> Chat[RunChatClient]
    Chat --> Context[RunContext]
    Context --> Model[IModelClient]
    Model --> Prompts[ResearchContextProvider]
    Model --> Provider[Shared IChatClient]
    CLI --> Planner[PlanRunner and HarnessAgent]
    Planner --> Provider
    Provider --> SDK[OpenAI SDK and research SSE decoder]
    Loop --> Function[ToolInvocationMiddleware and AIFunctionFactory]
    Function --> Context
    Context --> Dispatch[Run tool dispatcher]
    Dispatch --> Local[ILocalTools]
    Local --> Documents[Document formats and OCR]
    Local --> Web[Pages and downloads]
    Web --> Decoder[IDownloadDecoder]
    Decoder --> Documents
    Dispatch --> External[MCP session]
    Dispatch --> Clarification[User clarification]
    Context --> Observer[Progress observer]
```

Arrows show runtime calls. [ProjectBoundaryTests](../tests/SimpleAgent.Tests/Architecture/ProjectBoundaryTests.cs) and [DesktopBoundaryTests](../tests/SealBot.Tests/DesktopBoundaryTests.cs) check the build dependencies.

## Explicit skill selection

The host supplies ISkillLoader to the research runner, planner and saved tasks. The
[local adapter](../src/SimpleAgent.Skills/LocalSkillLoader.cs) owns filesystem validation,
bounded reads and Agent Framework discovery. The orchestration assembly defines the skill
contract and depends only on Models and Abstractions within the solution. SealBot resolves the loader
from the host during preview, activation and use.

For standalone .NET consumers, reference SimpleAgent.Skills and rebuild to use the original
AgentRunner, PlanRunner and SelectedSkill entry points. Their namespaces and call signatures stay
the same. The adapter supplies the default local loader for these constructors.

## Tool results and terminal output

[ToolExecution](../src/SimpleAgent.Models/Tools/ToolExecution.cs) pairs the original call with the full model
response. [DocumentReceipt](../src/SimpleAgent.Models/Tools/DocumentReceipt.cs) builds that response together
with the final URL, archived snapshot or ZIP member name. A failed checkpoint discards the original evidence.

[ToolTrace](../src/SimpleAgent/Terminal/ToolTrace.cs) orders the details shown in the CLI. Keep formatting
for document reads and table results in [DocumentTrace](../src/SimpleAgent/Terminal/DocumentTrace.cs) and
[TableTrace](../src/SimpleAgent/Terminal/TableTrace.cs). Ordinary previews use up to 180 characters plus an
ellipsis. Query rows and matched quotes retain their full text. A clarification shows only an acknowledgement.
[RunTrace](../src/SimpleAgent/Terminal/RunTrace.cs) sends the same timestamped, sanitized event to the display
and the JSONL recording. Replay renders the stored events without calling the tools.

## Run and conversation lifetimes

1. A CLI invocation builds one host. Replay exits through the recording reader without registering model services. An evaluation shares its request ceiling across the batch.
2. SealBot creates its host on first use. A new conversation clears the previous response ID and attachments. A successful MCP reconnection replaces the previous session. Closing the window disposes the connection and host. With [named sessions](running-tasks.md#named-sessions), the CLI and desktop use a shared [checkpoint store](../src/SimpleAgent.Hosting/Sessions/ConversationStore.cs) for the last completed response ID.
3. [AgentRunner](../src/SimpleAgent.Logic/ResearchRunner.cs) creates a HarnessAgent and an AgentSession per task. [RunContext](../src/SimpleAgent.Logic/RunContext.cs) owns the limits, document catalog, history and optional browser session. For [team review](team-review.md), the runner reserves a turn and starts a separate tool-free ChatClientAgent after research. Multiple calls in one response use the same snapshot. The next turn sees newly opened files.
4. [RunHistory](../src/SimpleAgent.Logic/RunHistory.cs) allows one recovery for an empty failed search and one for a premature answer with pending checks. Each requires space for both a retry and a final turn. Unresolved checkpoints prevent completion. Transport failures preserve the HTTP status and do not trigger automatic resubmission.
5. [RunUsage](../src/SimpleAgent.Models/Runs/RunUsage.cs) totals completed model turns. An unreported count makes the total unknown. The evaluation observer also checks for requests without a completed response.

### Tool dispatch

The shared model connection uses [a circuit breaker](../src/SimpleAgent.Hosting/Hosting/ModelCircuitHandler.cs)
for transient outages. It does not repeat provider calls. The [public read policy](../src/SimpleAgent.Web/ReadResilience.cs)
allows one retry for selected rejection statuses within the existing deadline. This policy is separate
from application-level search recovery and checkpoint repair.

The [framework walkthrough](agent-framework.md) compares the original and current implementations.
HarnessAgent builds a single FunctionInvokingChatClient for tool calls. The outer loop evaluator resumes the same
session with no new user input only when the adapter returns a recovery continuation. Its experimental API
is isolated in `AgentRunner.ConfigureRecovery`. Every model request consumes the same task budget.
[RunChatClient](../src/SimpleAgent.Logic/RunChatClient.cs)
uses the provider response ID as the framework conversation ID so only new results return to the adapter.
[RunFunction](../src/SimpleAgent.Logic/RunFunction.cs) binds the current tool names and preserves typed
executions in the returned messages. Keep these bindings local to the task. The OpenAI adapter still
builds the provider's strict tool schemas and streams progress directly to the host.

In [Chat Completions mode](providers.md), the adapter retains the conversation in process.
A weak table associates each opaque continuation object with its messages. Other tasks cannot select
that history by guessing or reusing the text of the ID. The SDK receives the messages and current
tool declarations without a server continuation.

The optional [research journal](durable-execution.md) intercepts completed provider turns and tool
receipts in the run context. The harness rebuilds the same order, IDs, approvals and budget accounting
on resume. The CLI owns storage. [User-managed notes](memory.md) remain separate from task checkpoints.
[Tool policies](policies.md) narrow the per-turn declarations and dispatch permissions before model input.

The [research context provider](../src/SimpleAgent.OpenAI/Context/ResearchContextProvider.cs)
composes instructions and trusted developer messages for each provider request. This lets evidence,
available tools and recovery state change inside a single Harness run. The explicit invocation context
constructor is experimental in 1.28. Direct model tests use the same composition without a session.

The CLI [planner](../src/SimpleAgent.Logic/Planning/PlanningRunner.cs) uses a separate HarnessAgent
with the built-in todo and mode providers. Its [chat client](../src/SimpleAgent.OpenAI/PlanningChatClient.cs)
disables stored output. This keeps history under the control of the harness's context window strategy.
It shares the host's provider, timeout and request budget settings. It never binds research functions.
For explicitly named plans, [PlanningSessionStore](../src/SimpleAgent.Hosting/Sessions/PlanningSessionStore.cs)
calls the agent's own session serializer and deserializer. A failed run leaves the previous JSON file intact.

[RunToolDispatcher](../src/SimpleAgent.Logic/RunToolDispatcher.cs) checks each function against the
names offered at the start of the turn. Hosted search runs at the provider. A clarification channel
can be used once per run. External names keep their external schema and executor even when a newly
selected file enables a local reader with the same name. The connected session must offer the requested
name. A disabled function or a missing executor produces a tool error with the original call ID, so
the remaining calls in the batch can still run. The final turn is reserved for an answer.

## Saved task execution

[Deep Research](deep-research.md) adds an optional brief and assessment to the saved task.
The host derives questions, source links and coverage from committed steps. Parallel workers
receive the previous dependency groups. The execution ledger remains shared. A bounded check
can extend the pending plan. A tool-free review precedes synthesis and local claim validation.
[Quality checks](research-quality.md) bind per-claim and per-requirement judgments to their
original positions. After local validation a second isolated request reviews the draft.
Each correction reserves an attempt in the task checkpoint before another synthesis.
The desktop and exporter build the citation index from saved observations on demand.

[Specialist teams](agent-teams.md) use a single local supervisor. The approved plan determines
role assignments. The registry restricts worker tools and the host resolves pinned routes.
Each session reads only the inputs permitted for its role. The shared workspace projects
accepted results from the existing checkpoint. Every model attempt is charged under the
same execution lock, including concurrent branches and review requests.

[WorkEngine](../src/SimpleAgent.Hosting/Tasks/WorkEngine.cs) checks ownership, holds the execution lease,
opens verified resources and prepares the plan. [WorkPipeline](../src/SimpleAgent.Hosting/Tasks/WorkPipeline.cs)
runs pending steps, selects local results or model calls and validates the evidence. Both use the same
execution object for budget charges and checkpoints. [WorkFailurePolicy](../src/SimpleAgent.Hosting/Tasks/WorkFailurePolicy.cs)
classifies failures before the engine saves the state and decides whether to propagate the exception.

The CLI and desktop use IWorkStore for user actions and recovery. Execution holds IWorkLease
and reads committed snapshots through IWorkRepository without attempting recovery. The worker
uses IWorkDispatcher for atomic claims and quota settlement.

## Conversation context and long-term memory

[ConversationContext](../src/SealBot/Conversations/ConversationContext.cs) tracks the visible exchanges
in one SealBot conversation. [ChatReplay](../src/SealBot/History/ChatReplay.cs) builds a bounded
reference when the user reopens a chat, changes pins or compacts the conversation. The history
store retains the transcript, pinned positions and compaction boundary. It can rebuild the text
after a restart without storing a second summary. See [context limits](context.md).

[MemoryStore](../src/SimpleAgent.Hosting/Memory/MemoryStore.cs) owns the SQLite notes for the
selected profile. The desktop and CLI use the same editor contract. The research adapter only
needs recall. These paths meet at the profile.

```mermaid
flowchart LR
    U[User message] -->|After a successful reply| S[Local suggestion]
    S -->|Review and confirm| E[Review changes]
    C[CLI or manual edits] --> E
    E -->|Check conflicts and snapshot| P[(Profile notes)]
    Q[Research question] --> R[Rank notes]
    P --> R
    R -->|Up to four matches| A[First model request]
    F[Find related or CLI find] --> R
    R -->|Local search| L[Local results with sources]
```

[MemoryReview](../src/SimpleAgent.Hosting/Memory/MemoryReview.cs) compares a proposed write with
a snapshot of the profile. The store checks that snapshot again inside the write transaction.
A concurrent change invalidates the review. SQLite triggers record source changes, invalidate
cached vectors after text edits and remove both metadata and vectors on deletion.

[SemanticIndex](../src/SimpleAgent.Hosting/Memory/SemanticIndex.cs) optionally embeds the query
and uncached note text on loopback. After the asynchronous lookup, the store checks the profile
and excludes changed or deleted notes. [MemoryRanking](../src/SimpleAgent.Hosting/Memory/MemoryRanking.cs)
orders the remaining matches. Local editors retain IDs and sources. Prompt recall projects only
the category and text. See [storage and privacy](memory.md#selection-and-privacy).

## Indexed library retrieval

SealBot keeps standard libraries and saved tasks on the existing immutable document path.
For indexed chat, [LibraryIndex](../src/SealBot/Library/LibraryIndex.cs) discovers the approved
sources and refreshes the SQLite database. [LibraryScan](../src/SealBot/Library/LibraryScan.cs)
commits the changed files, chunks and deletions together. Cascading deletes invalidate vectors.
The catalog and history fingerprints omit new fields for standard libraries.

[LibraryRanking](../src/SealBot/Library/LibraryRanking.cs) combines full-text and optional vector
candidates within a token allowance. [LibraryResult](../src/SealBot/Library/LibraryResult.cs)
rechecks selected file hashes and loads only those attachments. The domain validates each
excerpt against the decoded document before the first model request. The desktop displays
retrieved excerpts separately from the model's answer. See [evaluation](library.md#offline-evaluation).

During a question, [LibraryRetrieval](../src/SealBot/Library/LibraryRetrieval.cs) adapts the selected
index to [ILibraryTools](../src/SimpleAgent.Abstractions/ILibraryTools.cs). It forwards MCP calls
to the existing connection. The runner dispatches only enabled operations through the same file-read
policy as other local readers. The first passages seed a per-question reference list. Search and
navigation can extend it within a [budget](../src/SealBot/Library/RetrievalBudget.cs). Following a
reference requires a phrase from an existing passage and looks only inside the approved selection.
The UI checks quotations against the final snapshots even if the model skipped explicit verification.

```mermaid
sequenceDiagram
    participant Chat as SealBot
    participant Agent as Agent loop
    participant Library as Local library
    Chat->>Library: Rank initial passages and validate originals
    Chat->>Agent: Question and numbered excerpts
    loop While evidence is incomplete and budget remains
        Agent->>Library: Search, read, follow or verify
        Library-->>Agent: Excerpts with references, verdict or error
    end
    Agent-->>Chat: Answer with quotations
    Chat->>Chat: Check citations and display provenance
```

## Research workspace

[ChatArchive](../src/SealBot/History/ChatArchive.cs) owns the SQLite transaction for a saved
answer and its optional evidence. The owner scope is the same as for chat history. A snapshot
is never replayed into a new provider conversation. [SqliteProjects](../src/SealBot/Workspace/SqliteProjects.cs)
checks the owner and project revision before updating project details and membership. Foreign
keys remove links on chat deletion and leave chats intact on project deletion.

[WorkspaceViewModel](../src/SealBot/ViewModels/WorkspaceViewModel.cs) loads a snapshot through
the workspace store. Capture checks the project and its member revisions before and after reading
the transcripts. [Evidence links](../src/SealBot/Workspace/EvidenceLink.cs) recheck the final
answer against its own excerpts. [Report export](../src/SimpleAgent.Documents/Reports/ResearchDocument.cs)
writes to a temporary file before publishing to a new path. Only project memory can be queued
as separate context, subject to a fresh membership check and approval for one question.
See the [workspace guide](workspace.md) for retention and export behavior.

## SealBot desktop state

[App](../src/SealBot/App.xaml.cs) supplies the Windows dialogs, palette and UI synchronization context.
[MainWindow](../src/SealBot/MainWindow.xaml) binds input, files, MCP servers, status and commands to
[ConversationViewModel](../src/SealBot/ViewModels/ConversationViewModel.cs). Window chrome, focus, selection,
scrolling and the final close event stay in the view. Enter invokes the same command as the send button.
Shift + Enter inserts a line break.

[SubscriptionControl](../src/SealBot/Views/SubscriptionControl.xaml) owns provider, model and effort
menus and remaining quota. It detaches from the conversation on unload or replacement. The window
continues to adapt the brand and display modes to the available header width.

The session reports progress and questions through [IChatFeedback](../src/SealBot/Conversations/IChatFeedback.cs).
A pending clarification temporarily enables the editor while keeping file changes and new runs disabled.
Stop cancels the active run. Closing waits for it to finish before disposing of the session exactly once.
A new chat clears the transcript and draft while keeping connected servers.

[TranscriptViewModel](../src/SealBot/ViewModels/TranscriptViewModel.cs) groups steps between messages.
Answer, Activity and Trace change which steps are visible.
[TranscriptView](../src/SealBot/Views/TranscriptView.xaml) owns the scroll viewer and delegates pixel scrolling
to a recycling panel. The transcript retains all entries while the panel creates views near the viewport.
[TranscriptPanel](../src/SealBot/Views/TranscriptPanel.cs) targets the end during an append if the reader
is already following a scrollable transcript. During history navigation it can defer recycling up to 12
previously displayed rows per measure pass, within eight viewport heights of the last layout. Larger jumps
and automatic following use normal recycling. Only automatic following preloads a fifth of a page on
each side of the viewport. The scroll host handles changes to existing rows and the viewport.
[MessageViewState](../src/SealBot/Views/MessageViewState.cs) keeps selection offsets and checklist view models
under weak keys using message identity. It holds no controls or documents. Identical replies remain independent.
[AnswerView](../src/SealBot/Answers/AnswerView.cs) builds a selectable FlowDocument for the WPF document viewer.
It records the source spans of embedded cards while rendering. Copy uses those spans in reverse order so
earlier positions remain valid. The viewer forwards wheel input to the transcript and restores the text
selection once the template is loaded. A minimal viewer template in TranscriptView keeps the document
inside the transcript scroll host. The document inherits the viewer font through an explicit binding.
[Scrolling tests](../tests/SealBot.Tests/TranscriptVirtualizationTests.cs) exercise the real panel on an STA thread.
[Command tests](../tests/SealBot.Tests/ChatCommandTests.cs) use a scripted session and fake dialogs.
[Binding tests](../tests/SealBot.Tests/BindingTests.cs) check the command names in the window and dependencies
between the window, view models and session.

## Session cleanup

[ChatConnections](../src/SealBot/Conversations/ChatConnections.cs) keeps the active MCP session until
discovery succeeds. A cancelled handover closes the candidate. After a successful switch, failure to
close the previous session appears as an activity warning. The new server list remains active.
If [MCP discovery](../src/SimpleAgent.Mcp/McpToolSession.cs) and cleanup both fail, the original
exception is rethrown with the secondary error in its `Data["McpToolSession.CleanupError"]` entry.

[Browser shutdown](../src/SimpleAgent.Web/Interactive/InteractiveWebSession.cs) tries each page before
closing Chromium, Playwright and the session gate. Each page cancels pending requests and closes its
context even if a cancellation callback fails. Multiple shutdown failures are collected in close order.

## Extending one boundary

[AgentInstructions](../src/SimpleAgent.Presentation/AgentInstructions.cs) composes the prompt for each turn.
The host supplies a clock. A chat request reads it once for both the local date and the meaning of “last year”.
[ResponsesRequestBuilder](../src/SimpleAgent.OpenAI/ResponsesRequestBuilder.cs) chooses whether to offer search
and maps the resulting text to provider roles. Search guidance and document reader guidance are independent.
[PromptContractTests](../tests/SimpleAgent.Tests/OpenAI/PromptContractTests.cs) inspect the serialized requests.

Use [WidgetTextLimits](../src/SimpleAgent.Models/Presentation/WidgetTextLimits.cs) for the block size and string
lengths shared with the desktop parser. [WidgetPromptTests](../tests/SealBot.Tests/WidgetPromptTests.cs) check
the rendered instructions and exercise the parser at each limit and one character beyond it.

- **New local operation** — declare availability in [ToolAvailability](../src/SimpleAgent.Models/Runs/ToolAvailability.cs), describe the provider schema in [Schemas](../src/SimpleAgent.OpenAI/Schemas), and register a handler in [Tools](../src/SimpleAgent.Tools). The public OpenAI Toolbox delegates to the same dispatcher for compatibility. Keep provider field names inside the protocol and argument adapters.
- **New attachment** — implement [IAttachmentFormat](../src/SimpleAgent.Abstractions/IAttachmentFormat.cs) and set its priority before the UTF-8 fallback. A decoder error ends selection. Explicitly decide whether archives and public downloads may contain that format. Local PDF OCR stays disabled for remote files and ZIP members.
- **New desktop card** — add a typed payload under [Data](../src/SealBot/Answers/Data), validate it in [WidgetParser](../src/SealBot/Answers/Parsing/WidgetParser.cs), and build the control in [AnswerWidget](../src/SealBot/Answers/AnswerWidget.cs). Unknown or malformed blocks stay readable as code. The public topic types retain their original namespace. Prompt text lives in [Prompts/v1](../src/SimpleAgent.Presentation/Prompts/v1).
- **New evaluation scenario** — use a scripted stream or typed client and fixed expectations. Keep live requests out of CI. The CLI smoke check uses an unlabelled row with a missing attachment to verify Python input and reporting without contacting the provider.

The [architecture review of v0.46.15](architecture-review.md) records the findings, reproduction steps and proposed changes in Russian.

## Measuring SealBot

The [performance probe](../build/SealBot.Performance) is a development executable. Each sample needs its own
process to measure first use and memory without a test host or previous chat. It references SealBot to reuse the
actual window and transcript bindings. Neither application references the probe. CI builds it with the solution.
Run the [offline measurements](sealbot-performance.md) on an idle Windows desktop for comparable timings.
The [virtualization comparison](transcript-virtualization.md) includes a repeat run of the v0.48.0 baseline.
The [append comparison](transcript-append-performance.md) records the v0.49.0 and v0.49.1 runs.
The [Markdown rendering comparison](markdown-rendering-performance.md) covers v0.49.1 and v0.49.2.
The probe now assigns its window before the dispatcher starts and checks for a single light-themed window.
Apply the same startup fix to older baselines so that WPF does not also open the normal chat window.

The [topic detection comparison](topic-detection-performance.md) isolates the first call in v0.49.2 and v0.49.3
and measures its effect on the first turn in the chat window.
The [scroll comparison](transcript-scroll-performance.md) measures first and repeat visits to mixed answers
in histories of 100, 500 and 1000 turns using the `scroll` scenario.

The [performance checks](performance-regression.md) run on Windows after publication checks. Earlier
comparisons cover [Trace](trace-performance.md), [chat resets](session-memory-lifecycle.md) and
[startup](startup-performance.md).

[Build output cleanup](build-artifacts.md) covers temporary publishes, measurement history and manual
removal of solution build outputs.

## Verification on Windows

Run the following commands at the repository root with .NET 10, Python 3 and PowerShell 7.

```powershell
dotnet build SimpleAgent.slnx -c Release
pwsh -File build/verify-rules.ps1
pwsh -File src/SimpleAgent/bin/Release/net10.0/playwright.ps1 install chromium --only-shell
dotnet test SimpleAgent.slnx -c Release --no-build --settings tests/coverage.runsettings --results-directory obj/coverage
pwsh -File build/verify-publish.ps1
```

[Offline verification](../.github/workflows/verify.yml) runs these checks on Windows. The browser tests use local fixtures. Coverage reports are separate for the two test hosts.

### Concurrent library edits

SealBot compares the originally displayed library with the current catalog under the file lock
before updating or deleting an entry. Reopen the editor if another window changed that selection.

### Desktop adapter boundary

SealBot uses shared progress and diagnostic contracts in SimpleAgent.Abstractions. Their existing
namespaces and type forwarders preserve compatibility. The desktop assembly references only Hosting,
Abstractions, Models and Logic among the SimpleAgent assemblies.

### Per-run services and scheduling

The host injects a dispatcher factory for each independent run and a planning client factory for
initial plans and repairs. Standalone constructors retain the default dispatcher. ScheduleWorker
asks IWorkEngine to claim and settle work using the engine's queue. Engines without scheduling
return no claims. Custom stores need only implement the public task operations.

### Saved tasks

Task evidence, identifiers, decisions, receipts and budget rules live in SimpleAgent.Models/Tasks.
Public task values keep their original namespaces. Hosting forwards their previous assembly identities.
SimpleAgent.Logic/Tasks owns the parallel join and validation workflow. Hosting supplies the callbacks
that access saved snapshots and providers, parses planner errors, and owns the SQLite transaction
and lease. WorkItem remains a host checkpoint facade for existing CLI and desktop consumers.

### File selection

Chat snapshots the read-only selection before asynchronous work. Desktop tasks use WorkSetup,
which copies the file and knowledge lists. The public StartAsync and StartValidatedAsync array
overloads remain for existing clients and delegate to the same snapshot path.

### Attachment dispatch

CLI sessions, saved tasks, desktop libraries, archive members and downloads share the host's
IAttachmentLoader. Register IAttachmentFormat handlers in priority order before resolving it.
Host handlers precede built-ins. The first matching handler owns malformed inputs as well.
Standalone callers retain the built-in order and the text fallback through AttachmentReader.

IPlanRunner and IRunJournal are defined in SimpleAgent.Abstractions. They retain their
SimpleAgent.Logic namespace and assembly forwarders for existing consumers.

### Shared adapter contracts

The local function dispatcher, web reader and conversation store interfaces live in
SimpleAgent.Abstractions. Their original namespaces and assembly forwarders preserve existing callers.
Implementations and their dependencies remain in Tools, Web and Hosting.

### Standalone entry points

SelectedSkill, legacy runner constructors and WorkItem.Export use standalone factories.
Applications with a host resolve ISkillLoader and IWorkResultExporter from the service provider.
Register overrides before AgentHost.Register to replace the host defaults.

The IReviewAgent contract lives in SimpleAgent.Abstractions. SimpleAgent.Logic forwards the original
type and retains the review orchestration and implementation.

IAgentSessionStore and ISkillLoader expose Agent Framework sessions. IReviewFormat exposes
ChatResponseFormat. These three SDK-specific contracts stay in Logic so that Abstractions only
depends on Models. ProjectBoundaryTests checks both the exception list and project references.
When a contract no longer requires the SDK, move it to Abstractions with a type forwarder.

## Saved task boundaries

WorkSnapshot in Models owns the immutable plan, results and usage history. WorkItem keeps the host-specific
policy, export API and evidence. Logic applies acceptance, rejection and late settlement through TaskTransitions.
TaskWorkflows selects parallel groups and allocates tool budgets. Hosting validates documents, reads step JSON
through WorkEnvelopeCodec and persists the resulting changes. The serialized property names remain unchanged.

SealBot's SubscriptionState uses ISubscriptionAccess for account sessions and model selection. Each session
owns a separate connection. The desktop keeps cancellation and preference handling in the UI.
