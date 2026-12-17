# From a hand-written agent loop to Microsoft Agent Framework

[Back to the README](../Readme.md) · [Original AgentRunner](https://github.com/ntulenev/SimpleAgent/blob/0aef3709a96963b9d8e771da6b57deba0724a9d6/src/SimpleAgent.Logic/AgentRunner.cs) · [Current AgentRunner](../src/SimpleAgent.Logic/ResearchRunner.cs)

An **agent** takes a task, uses a model to decide what to do next and returns an answer.
The **harness** is the code around the model. It decides which tools are available, runs them,
sends the results back to the model, tracks the request budget and checks whether the task is complete.

Before SimpleAgent 1.0, `AgentRunner` managed the entire loop. Version 1.0 used `ChatClientAgent`
and assembled the function loop and telemetry by hand. Since 1.1, `HarnessAgent` builds that pipeline
and manages the session across recovery attempts. SimpleAgent still controls file access, MCP permissions,
evidence checks and GAIA answer formatting. The CLI, SealBot and the GAIA evaluator share this design.

## Follow one calculation through the offline demo

Mars has two moons. If you need 12 prints of each moon, how many prints do you need in total?

Run the following command from the repository root with .NET 10. The demo needs no API key.

```powershell
dotnet run --project src/SimpleAgent -c Release -- demo --plain
```

The [demo transport](../src/SimpleAgent/Demo/ReplayHandler.cs) replays two recorded model responses.
The calculator runs locally. Before returning the second response, the transport checks the previous
response ID, the tool call ID and the calculated value.

| Step | What happens | What to look for in the trace |
| --- | --- | --- |
| 1 | The model reports a search result and requests multiplication. | Response `demo_search`, tool `calculator`, call ID `prints` |
| 2 | The calculator runs `multiply` with `2` and `12`. | `Result  24` |
| 3 | The harness sends the result with `call_id = prints` and `previous_response_id = demo_search`. | `Model turn 2` |
| 4 | The model answers the question and cites its source. | `demo_answer`, `2 model turns`, `1 local call` |

Why two IDs? A single response can contain several tool calls. `previous_response_id` identifies
the response to continue. Within that response, `call_id` matches each result to the call that
produced it. Two tools can return the same number, so matching results by value would be ambiguous.

## Write the loop yourself

All three C# examples focus on the multiplication step. This first version uses SimpleAgent's own
interfaces. `IModelClient` handles one exchange with the provider. `ILocalTools` parses and validates
the arguments and returns a `ToolExecution`. The example runs without attachments, external functions
or web access. It only executes calculator calls, even if the model asks for another tool.

```csharp
using SimpleAgent.Abstractions;
using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

static async Task<RunResult> RunManuallyAsync(
    IModelClient model, ILocalTools tools, CancellationToken token)
{
    const int maxTurns = 3;
    var task = new AgentTask("What is 2 × 12?", web: false, attachment: null);
    var history = new List<ToolContinuation>();
    var allowance = new AttachmentAllowance();

    for (int remaining = maxTurns; remaining > 0; remaining--)
    {
        token.ThrowIfCancellationRequested();
        var turn = task.WithTurnBudget(remaining, history.Count, pendingChecks: 0);
        var response = await model.SendAsync(turn, history.LastOrDefault(), token);
        if (response.Calls.IsEmpty)
        {
            return new RunResult(response, history);
        }

        if (turn.IsFinalTurn)
        {
            break;
        }

        var outputs = new List<ToolExecution>();
        foreach (var call in response.Calls)
        {
            token.ThrowIfCancellationRequested();
            var result = call.Name == ToolNames.CALCULATOR && turn.OffersBuiltInTool(call.Name)
                ? await tools.ExecuteAsync(call, null, allowance, token)
                : ToolExecution.Failed(call, "Only the calculator is enabled.");
            outputs.Add(result);
        }

        history.Add(new ToolContinuation(response, outputs));
    }

    throw new TurnLimitExceededException(maxTurns);
}
```

Check `IsFinalTurn` **before** running any tools. Imagine a model that asks to save a report on
the last turn. Writing the file would change the user's data with no turn left to tell the model
whether the write succeeded.

`ToolContinuation` also checks that every call has exactly one result. Invalid arguments produce
an error result, giving the model a chance to correct the call on the next turn.

The [original loop](https://github.com/ntulenev/SimpleAgent/blob/0aef3709a96963b9d8e771da6b57deba0724a9d6/src/SimpleAgent.Logic/AgentRunner.cs#L56-L125)
also takes a snapshot of available files, limits how much data tools can read, recovers from failed
searches, handles cancellation while waiting for a user reply and releases the browser session.

## Let Microsoft Agent Framework run the loop

For a function with a stable signature, start with `AIFunctionFactory.Create`. The caller supplies
an `IChatClient` configured for function calling and manages the client's lifetime.
This example uses [Microsoft.Agents.AI 1.28.0](https://www.nuget.org/packages/Microsoft.Agents.AI/1.28.0)
and [Microsoft.Extensions.AI 10.11.0](https://www.nuget.org/packages/Microsoft.Extensions.AI/10.11.0).

```csharp
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

static async Task<string> RunWithFrameworkAsync(IChatClient client, CancellationToken token)
{
    var multiply = AIFunctionFactory.Create(
        (decimal left, decimal right) => left * right,
        name: "multiply",
        description: "Multiplies two decimal numbers.");

    var agent = new ChatClientAgent(client,
        instructions: "Use the multiply tool for multiplication.",
        name: "Calculator",
        tools: [multiply]);

    var session = await agent.CreateSessionAsync(cancellationToken: token);
    var response = await agent.RunAsync("What is 2 × 12?", session, cancellationToken: token);
    return response.Text;
}
```

The factory derives the parameter schema from the C# signature. When the model requests `multiply`,
the framework invokes the function, collects its result and continues the conversation.
Reuse `session` for a follow-up question in the same conversation. Create a fresh session for an
independent task.

The model still decides whether to call the tool. If the task requires a verified calculation,
check that the call ran and inspect its result before accepting the answer.

This example uses the framework defaults. SimpleAgent adds a reserved final turn, MCP dispatch
and GAIA evidence checks. Microsoft's guides explain how [tool calling](https://learn.microsoft.com/dotnet/ai/conceptual/calling-tools)
fits into the [agent pipeline](https://learn.microsoft.com/en-us/agent-framework/agents/agent-pipeline).

## Let HarnessAgent assemble the pipeline

[Microsoft.Agents.AI.Harness 1.28.0](https://www.nuget.org/packages/Microsoft.Agents.AI.Harness/1.28.0)
provides a [configurable harness](https://learn.microsoft.com/en-us/agent-framework/concepts/harness)
with function invocation, session history, telemetry and optional tools. This example gives the
harness a dedicated chat client and limits it to multiplication. The example disposes the client
pipeline when the run finishes, so use a separate client for this example.

```csharp
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

static async Task<string> RunWithHarnessAsync(IChatClient client, CancellationToken token)
{
    var multiply = AIFunctionFactory.Create(
        (decimal left, decimal right) => left * right, name: "multiply");
    var agent = new HarnessAgent(client, new HarnessAgentOptions
    {
        Name = "Calculator",
        HarnessInstructions = "Use the multiply tool for multiplication.",
        ChatOptions = new ChatOptions { Tools = [multiply] },
        MaximumIterationsPerRequest = 3,
        DisableFileMemory = true,
        DisableAgentSkillsProvider = true,
        DisableWebSearch = true,
        DisableTodoProvider = true,
        DisableAgentModeProvider = true,
        DisableToolAutoApproval = true
    });

    using var telemetry = agent.GetService<OpenTelemetryAgent>();
    using var pipeline = agent.GetService<IChatClient>();
    var session = await agent.CreateSessionAsync(token);
    var response = await agent.RunAsync("What is 2 × 12?", session, cancellationToken: token);
    return response.Text;
}
```

## How SimpleAgent uses the harness

A tool's schema can change between turns. For example, opening a file inside an archive creates
a document handle. Readers should accept that handle starting with the next request.
SimpleAgent keeps its [schema builder](../src/SimpleAgent.OpenAI/Schemas/ToolSchemaMapper.cs)
and connects the provider to the framework's loop through a chat client adapter.

```mermaid
sequenceDiagram
    participant H as AgentRunner
    participant A as HarnessAgent
    participant F as FunctionInvokingChatClient
    participant C as RunChatClient
    participant R as RunContext
    participant T as RunFunction
    H->>A: CreateSessionAsync and RunAsync
    A->>F: User message
    F->>C: GetResponseAsync
    C->>R: Prepare the turn and call the model
    R-->>C: demo_search, calculator, prints
    C-->>F: ChatResponse with FunctionCallContent
    F->>T: InvokeAsync
    T->>R: Check permission and calculate 2 × 12
    R-->>T: ToolExecution
    T-->>F: FunctionResultContent with result 24
    F->>C: Result and ConversationId
    C->>R: Record the continuation and call the model
    R-->>C: demo_answer
    C-->>F: Answer with no pending calls
    F-->>A: Messages from the run
    A-->>H: AgentResponse
```

| Responsibility | Hand-written loop | SimpleAgent 2.0 |
| --- | --- | --- |
| Follow-up requests | `for` and `foreach` in `AgentRunner` | `FunctionInvokingChatClient` invokes functions in sequence and submits the results. |
| Session state | History and local variables in the loop | Each task gets its own `AgentSession` and [RunContext](../src/SimpleAgent.Logic/RunContext.cs). |
| Recovery | A `continue` statement restarts the loop. | The harness evaluates the last response and resumes the same session for an eligible retry. |
| Function calls | `FunctionCall` and a list of `ToolExecution` objects | [RunFunction](../src/SimpleAgent.Logic/RunFunction.cs) binds an `AIFunction` to the original call and returns `FunctionResultContent`. |
| Continuation | The runner passes `ToolContinuation` explicitly. | [RunChatClient](../src/SimpleAgent.Logic/RunChatClient.cs) checks `ConversationId` and `call_id` before building a `ToolContinuation`. |
| Tool permissions | The dispatcher checks each call. | `ApprovalRequiredAIFunction` pauses risky MCP calls. The [dispatcher](../src/SimpleAgent.Logic/RunToolDispatcher.cs) also checks the turn's permissions and the connected MCP definition. |
| Provider protocol | HTTP, SSE, function schemas and citations | [ResponsesClient](../src/SimpleAgent.OpenAI/ResponsesClient.cs) calls the shared `IChatClient`. The [OpenAI adapter](../src/SimpleAgent.OpenAI/ResearchChatClient.cs) preserves raw search statuses, missing usage fields and citations. |
| Observability | `IRunObserver` events and JSONL recordings | `OpenTelemetryAgent` adds tracing under the `SimpleAgent` source with message content collection disabled. |

### How the harness handles recovery

The function loop continues when the model asks for a tool. Sometimes the model stops asking for
tools before the task is complete. For example, a search can fail with no answer, or a proposed
answer can lack evidence from the required spreadsheet cell.

1. [RunHistory](../src/SimpleAgent.Logic/RunHistory.cs) allows one retry of each kind when there
   is still room for a retry and a final answer. The adapter returns a typed `ToolContinuation`.
2. The harness's `DelegateLoopEvaluator` recognizes that continuation and resumes the same session
   with no new user message. The adapter checks the conversation ID. The Responses API receives
   the corresponding developer instruction and the ID of the rejected response.
3. The next request consumes the same `SimpleAgent__MaxTurns` budget. The harness returns only
   the final iteration's messages. `RunResult` retains the complete evidence and usage history.

For example, the [combined recovery test](../tests/SimpleAgent.Tests/Logic/AgentFrameworkTests.cs)
starts with a failed search, reads the wrong cell, rejects a guess, reads the correct cell and
returns `T99`. Those five requests use the entire five-turn budget.

Microsoft marks the loop evaluator API as experimental in 1.28.0. The opt-in for diagnostic `MAAI001`
is scoped to `ConfigureRecovery` in [AgentRunner](../src/SimpleAgent.Logic/ResearchRunner.cs).
Recheck the recovery tests when upgrading the package.

### Why these settings matter

- **One function loop.** `HarnessAgent` creates the `FunctionInvokingChatClient`. SimpleAgent
  configures that instance with the current task's functions, invocation order and error policy.
- **Explicit capabilities for research.** The application supplies versioned instructions and tool schemas.
  The harness's default web search, file memory, skill discovery, planning modes, todo tools and
  automatic approvals are disabled. The provider can still search when the task allows it.
  Granting the harness access to a shared working directory would require a separate file store.
- **State belongs to one run.** The host can share `AgentRunner` through dependency injection.
  Each run owns its document catalog, optional browser session, `AdditionalTools` list and history.
  SealBot and [named CLI sessions](running-tasks.md#named-sessions) resume the last successful response ID.
  The adapter forwards
  only the current batch of tool results. It keeps previous files out of shared framework state.
- **Tool order and permissions.** With `AllowConcurrentInvocation = false`, selecting an attachment
  and reading a file happen in sequence. Both calls use the same snapshot of permissions, so
  the new selection takes effect on the next turn. Unknown names go to a rejection handler.
  Naming a tool in a model response cannot register it.
- **Preserving evidence.** The adapter keeps the original arguments even when the JSON is malformed.
  Each function result stores a typed `ToolExecution` in `RawRepresentation`, including evidence
  checks, images and sources. The final message receives a `RunResult` only after the evidence checks
  pass. A failed check therefore appears in telemetry as a failed run. Moving a session between
  processes would require a separate storage format.
- **Limits and errors.** `MaximumIterationsPerRequest` bounds the framework loop. `RunContext`
  counts actual model requests, including search retries and attempts to correct an unverified answer.
  `SimpleAgent__MaxTurns` defaults to 6. With `MaximumConsecutiveErrorsPerRequest = 0`, unexpected
  exceptions propagate to the caller immediately. Expected tool failures return to the model
  through `ToolExecution.Failed`.
- **Telemetry.** If the host uses OpenTelemetry, subscribe to the trace source with
  `AddSource("SimpleAgent")`. The project does not configure an exporter. CLI traces and JSONL
  recordings have separate settings and may contain task data.

### Choose where history lives

See [context budgets](context.md) for sizing and examples. The planning settings below are defaults.


The [CLI planner](../src/SimpleAgent.Logic/Planning/PlanningRunner.cs) is a small example of a native
harness session. Try `dotnet run --project src/SimpleAgent -- plan "Design a release checklist"`.
The shared provider is an OpenAI Responses client adapted with `AsIChatClient`.
With `plan --session NAME`, the host restores the agent's serialized session before calling `RunAsync`
and replaces the local snapshot after success. The planner sets `StoredOutputEnabled = false` on each call.
The harness therefore has the messages
it needs to shorten the history. It exposes the todo tools and the current planning mode.
Switching to execution, file browsing, automatic skill discovery and web search are disabled.
With [`--skill`](skills.md), the host reads one explicitly selected instruction file through
`AgentFileSkillsSource`. The planner and research worker can use it without additional tools.

The experimental `MaxContextWindowTokens` and `MaxOutputTokens` settings give Harness a 32,768-token
application window and a 4,096-token output allowance. Its default `ContextWindowCompactionStrategy`
can discard older tool results and then remove old message groups. This can lose details. The runner
keeps the goal available and reserves the final request for a text answer. The
[planning tests](../tests/SimpleAgent.Tests/Integration/PlanningTests.cs) exercise a real mode lookup,
eight synthetic drafts, history reduction and a one-request limit through the SDK.

Research tasks instead send `previous_response_id` and the new inputs. Trimming a local copy would
leave earlier messages accessible on the server. An optional [checkpoint](running-tasks.md#named-sessions)
stores the ID across processes. A new task rebuilds the harness session, tool list and permissions.

### Pause one operation for review

For example, a server might offer a read-only order lookup and a tool that submits an order.
The host can require approval for both. [RunFunction](../src/SimpleAgent.Logic/RunFunction.cs)
wraps protected functions in `ApprovalRequiredAIFunction`. The framework returns a
`ToolApprovalRequestContent` with the call ID. The host displays the original name and arguments,
creates a response with `request.CreateResponse(approved)` and resumes the same session.
Denied calls produce correlated errors without contacting the server. A new call needs a new decision.

With a hand-written loop you would need to suspend dispatch, retain all pending calls and combine
accepted and denied results in their original order. The framework handles suspension and binding.
The application still decides which tools need consent and how a person can grant it.

### Choose an approach for your next project

For a small tool with a stable signature, start with `AIFunctionFactory.Create` and `ChatClientAgent`.
Use [agent middleware](https://learn.microsoft.com/en-us/agent-framework/agents/middleware/defining-middleware)
for shared diagnostics or to filter calls. If you need a custom provider protocol, permissions that
change between turns or strict evidence checks, put those rules behind an explicit interface and
test them with scripted responses. A hand-written loop is useful when learning the protocol or
when the application needs to control every transition.

SimpleAgent pays for this flexibility with an extra message conversion step and dependencies on
Microsoft packages. To try a different stateful provider, register its `IChatClient` and verify the
features you need, such as search, attachments and continuation by response ID. Measure answer
accuracy and token usage separately to find out whether the migration affects either one.

### Follow a tool through the 2.0 pipeline

1. [NativeFunctions](../src/SimpleAgent.Tools/Calculation/NativeFunctions.cs) creates the arithmetic
   and conversion functions with `AIFunctionFactory.Create`. Their C# parameters supply the schema.
   The schema transformer adds allowed operations and unit symbols. File tools still compute constraints
   such as valid handles from the current task.
2. The model receives `AIFunctionDeclaration` objects. These describe the tools without granting the
   provider permission to execute a local delegate. A response carries `FunctionCallContent`.
3. Harness dispatches the selected name through the approval and
   [invocation middleware](../src/SimpleAgent.Logic/Middleware/ToolInvocationMiddleware.cs).
   The binding keeps the original call ID and raw argument string for validation. A malformed call
   can produce a correlated error and let the next model turn correct it.
4. The next provider request carries `FunctionResultContent` with that ID and the conversation ID.
   The [provider substitution test](../tests/SimpleAgent.Tests/OpenAI/ResearchProviderTests.cs) runs this
   entire flow with a two-turn chat client that has no OpenAI SDK service.

The default adapter requires a continuation ID for each response. With a configured chat endpoint,
[LocalChatHistory](../src/SimpleAgent.OpenAI/Context/LocalChatHistory.cs) keeps messages in process
and sends the conversation with each request. See [provider capabilities](providers.md).

## Verify the behavior without an API key

```powershell
dotnet test tests/SimpleAgent.Tests -c Release --filter "Category=Logic|FullyQualifiedName~LongWorkflowTests"
```

- [AgentFrameworkTests](../tests/SimpleAgent.Tests/Logic/AgentFrameworkTests.cs) covers overlapping
  runs with identical call IDs, mismatched results, retry accounting, exceptions and OpenTelemetry tags.
- [ToolDispatchTests](../tests/SimpleAgent.Tests/Logic/ToolDispatchTests.cs) covers unauthorized writes,
  name collisions between external and local functions, and file selection within a batch.
- [LongWorkflowTests](../tests/SimpleAgent.Tests/Integration/LongWorkflowTests.cs) exercises tasks that
  take 11–14 turns and involve real archives, SQL queries, calculations and final answer checks.
