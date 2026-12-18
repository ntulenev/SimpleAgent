# Managing context

[Settings](cli-reference.md#configuration-and-limits) · [Providers](providers.md) · [Tests](../tests/SimpleAgent.Tests/OpenAI/ResearchWindowTests.cs)

The model context is the input and answer space for one request. The run budget (`SimpleAgent__MaxTokens`)
uses provider-reported usage across requests and stops subsequent work after the threshold is reached.

## What the desktop preview covers

Type a follow-up, then open **Context** and choose **Preview next request**. The inspector
shows the draft and any local transcript reference, including pinned exchanges. If the provider
thread will continue directly, the preview says so. It also lists the library and file count.

The actual request can include [profile notes](memory.md#selection-and-privacy), library excerpts,
file contents, instructions and tools that the preview omits. The [context meter](sealbot.md#context-meter)
estimates the last visible request. Use Trace for reported usage and the
[token guide](how-the-agent-works.md#token-management) for cumulative limits.

| To keep a detail available | Action |
| --- | --- |
| Preserve the exact wording in one conversation | [Pin its question and answer](sealbot.md#compact-and-pin) before compacting. |
| Carry a preference into other chats | [Save a note](memory.md#suggestions) in the active profile. Compaction never creates notes. |
| Verify a value against the original file later | Retain the [attachment](sealbot.md#local-chat-history) or attach it again. Summaries can omit details. |

## Research

```powershell
$env:SimpleAgent__ResearchContextTokens = '32768'
$env:SimpleAgent__MaxToolResultTokens = '2048'
$env:SimpleAgent__MaxExternalTools = '8'
dotnet run --project src/SimpleAgent -- ask --file examples/docx/dispatch-brief.docx --no-web "How many sealed crates went to Elm Quay?"
```

Chat Completions uses a 32,768-token window by default. Responses opts in through
`SimpleAgent__ResearchContextTokens`. Both reserve 1,024 tokens for output. When a window is enabled,
the adapter counts instructions, schema text, visible message text, calls and results with the bundled
Microsoft.ML.Tokenizers `o200k_base` encoding. It estimates message framing. Provider tokenization,
hidden conversation state and image costs can differ. The estimate is a planning aid, not a billing limit.

- Local history drops complete older conversations first. Within the current question it drops old assistant
  exchanges together with their results and images. The question, its guidance and the most recent exchange
  stay together. A request that still exceeds the window fails before network I/O.
- Responses sends new input and a continuation ID. The client can budget the outgoing payload only.
  It cannot remove messages already held by the provider.
- A tool result over the configured text limit becomes an explicitly marked excerpt containing a prefix,
  a passage matching terms in the question and a suffix. The original execution, call ID and
  checkpoint metadata are preserved. No additional inference runs. Exact text can be lost, including
  details inside long JSON values. Raise the limit for tasks requiring full records.
- The optional MCP limit prioritizes retries, then literal name mentions, then matching words in names
  and descriptions. Ties use ordinal name order. Built-in tools continue to follow attachment and task
  permissions. Filtering affects declarations and execution on that turn. It cannot grant permissions or
  bypass approvals. Leave the cap unset when a large workflow must discover unrelated tools.

Hosts implementing `IContextObserver` receive a `ContextBudget` before transport, including on overflow.
It separates estimated input, output reserve, evicted messages and the configured window. An unknown
window has no percentage. A provider continuation can have additional hidden history.

The trace reports estimates and the number of removed messages without logging the discarded text.
Use the [evaluation suite](evaluation.md) to compare accuracy and provider-reported usage on the same tasks.

## Automatic compaction in SealBot

Before a follow-up with at least two completed exchanges, SealBot estimates the new question plus
the larger of the last visible request and the accumulated conversation text with its output reserve.
The trigger is `SimpleAgent__AutoCompactPercent` (80 by default, 1–100 to adjust, 0 to disable).
When no window is configured it uses 32,768 tokens for this local decision. This fallback does not
establish the provider's context size. A previous eviction can also trigger compaction.

When a shorter reference is available, SealBot starts a fresh continuation using a structured summary
and up to three recent pairs. It targets half the available text budget and keeps the original transcript
and active attachments. Only displayed exchanges can be reconstructed. Remote tool state and hidden
history do not transfer. Normal request checks still apply and can reject an oversized question.
No additional model request is made. This setting does not change CLI or saved task execution.

A large restored reference can also shrink before the first follow-up in a smaller configured window.
[Inspect the next local reference](sealbot.md#context-inspector-and-restart), use `/compact` or pin
critical exchanges before continuing. See [retention and token measurements](context-benchmarks.md).

## Review

Research excerpts and [review handoffs](team-review.md) look for the largest number of distinct
question terms within 256 characters. This works inside a single long line, including serialized
tables. Matching ignores case. A passage can match the question and still contain outdated facts.
The draft does not influence ranking. Both operations run locally without a model call.

## Planning

`SimpleAgent__PlanContextTokens` configures the native Harness context window. It defaults to 32,768
and must be at least 8,192. The harness reserves 4,096 tokens for output. The planner preserves the
current user goal when reducing older history. No research tools or external selectors run in this mode.
