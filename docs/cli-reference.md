# CLI reference

[README](../Readme.md) · [Getting started](getting-started.md) · [Tool guide](agent-tools.md)

- [Commands and tools](#commands-and-tools)
- [Configuration and limits](#configuration-and-limits)

## Commands and tools

[Tool examples](agent-tools.md) · [Tool reference](tool-reference.md) · [Timeline](developer-experience.md#reading-the-timeline)

| Command or flag | Behavior |
| --- | --- |
| `chatgpt [question] [options]` | [Run the same agent via Codex](sealbot.md#chatgpt-via-codex) with the usual `ask` options. Omit the question for interactive chat. Type `/exit` to quit. |
| `chatgpt task` | Run or resume background tasks with the usual `task` arguments using Codex. |
| `chatgpt task worker` | Run due tasks saved with the current Codex model, including schedules created in SealBot. |
| `chatgpt plan`, `chatgpt eval gaia` | Use the same planning and evaluation arguments with a ChatGPT login. |
| `demo` | Runs the fixed offline example through the same HTTP response parser, tool dispatcher and terminal renderer as a live task. |
| `ask "question"` | Starts a fresh live session. OpenAI chooses among the tools advertised for this run. |
| `task start NAME "goal"` | [Plan and execute a saved task](autonomous-tasks.md). Use `--plan-only` to stop for review or `--validate` to [check claims](autonomous-tasks.md#checked-tasks). |
| `task start NAME --adaptive --file A --file B "goal"` | [Choose a local task strategy](routing.md#adaptive-saved-tasks). Combine with `--plan-only` for review. |
| `task evidence NAME` | Inspect saved findings and source excerpts. |
| `task answer NAME "reply"` | Save a requested clarification. Resume separately. |
| `plan "goal"` | Uses native planning tools and a compactable in-memory conversation. |
| `--session NAME` | Resumes a research session for `ask` or a [local plan](running-tasks.md#plan-a-task). Plans are separate by provider and Codex account. |
| `--clarify` | Enables one clarification and per-call MCP approvals on stdin during `ask`. |
| `--out file.md` | Enables `write_report` for this live task and selects the output filename. |
| `--record run.jsonl` | Saves the visible trace of a completed `ask` or `demo` run. |
| `compare before.jsonl after.jsonl` | [Compare two recordings offline](developer-experience.md). |
| `--skill DIR` | Apply one [local Agent Skill](skills.md) to `ask`, `plan` or `eval gaia`. |
| `--auto` | [Choose a strategy locally](routing.md) in `ask` or per task in `eval gaia`. |
| `--workflow` | [Check for evidence and allow one repair](workflows.md) in `ask` or `eval gaia`. |
| `--team` | [Reserve one request for independent review](team-review.md) in `ask` or `eval gaia`. |
| `--checkpoint NAME`, `--resume NAME`, `--pause-after N` | [Pause or resume research](durable-execution.md). |
| `memory PROFILE` | [Manage notes offline](memory.md) with `add KIND TEXT`, `list`, `show ID`, `search QUERY`, `find QUERY`, `edit ID TEXT` or `forget ID`. |
| `--memory PROFILE` | [Recall local notes](memory.md) during research. |
| `--mcp-config PATH` | [Load tool servers](mcp.md) from a configuration file. |
| `eval gaia --dataset PATH` | [Evaluate a dataset](gaia.md) with an optional report. |
| `replay run.jsonl [--plain]` | Plays a saved trace offline without a key. |
| `--file path` | Selects one attachment. Text, Markdown and JSON support 32 KiB. CSV, XLSX and ZIP support 4 MiB. DOCX, PNG, JPEG and PDF support 2 MiB. WAV and MP3 voice notes support 12 MiB and up to 30 seconds. |
| `--no-web` | Disables Wikidata lookups, hosted web search, live and archived page reads, and document downloads for the task. |
| `--plain` | Disables color, animation and replay pacing. Redirecting standard output or setting `NO_COLOR` also enables plain mode. |
| `--help` | Prints usage and exits. Running without arguments also shows help. |
| `Ctrl+C` | Cancels the active run and its in-flight request. |

## Configuration and limits

| Environment variable | Default | Meaning |
| --- | --- | --- |
| `OPENAI_API_KEY` | Required for `ask`, `plan`, live evaluation and SealBot | OpenAI project key. The demo uses an in-memory replay transport. |
| `SimpleAgent__SessionName` | Unset | Optional SealBot conversation name. CLI sessions require `--session`. |
| `SimpleAgent__AgentPolicies__*` | task defaults | [Consent rules and tool call budget](policies.md) for all research hosts. |
| `SimpleAgent__MemoryEmbeddingEndpoint` | unset | Optional loopback base URL for [local embeddings](memory.md#semantic-recall). |
| `SimpleAgent__MemoryEmbeddingModel` | unset | Local model served by the configured endpoint. Set both together. |
| `SimpleAgent__MemoryMinSimilarity` | 0.65 | Minimum cosine similarity for adding a semantic match, greater than zero and at most one. |
| `SimpleAgent__MemoryProfile` | unset | Optional SealBot profile for explicit [memory](memory.md). The CLI uses `ask --memory PROFILE`. |
| `SimpleAgent__ChatEndpoint` | unset | Optional Chat Completions base URI including the trailing slash. |
| `SimpleAgent__ChatApiKey` | unset | Dedicated chat credential, optional on loopback. |
| `SimpleAgent__Model` | `gpt-5.4-mini` | Model or deployment ID. Live runs need function calling, image input for pictures and hosted web search when enabled. |
| `SimpleAgent__CodexModel` | Codex default | Model for the `chatgpt` commands. Omit to use the default. Blank values fail at startup. Set it to the saved model to continue a task created with an explicit selection in SealBot. |
| `SimpleAgent__CodexEffort` | Codex default | Optional reasoning effort supported by the selected Codex model. Blank values fail at startup. |
| `SimpleAgent__TranscriptionModel` | `gpt-transcribe` | Audio model for a voice note. Uses the same project key. |
| `SimpleAgent__ResearchContextTokens` | 32768 for Chat, unset for Responses | Estimated outbound text budget including 1024 output tokens, minimum 2048. |
| `SimpleAgent__MaxToolResultTokens` | 4096 with a context budget, otherwise unset | Text excerpt size per tool, minimum 128. |
| `SimpleAgent__MaxExternalTools` | unset | Positive limit on MCP functions per turn. Built-in tools stay available. |
| `SimpleAgent__PlanContextTokens` | 32768 | Harness planning window, minimum 8192. |
| `SimpleAgent__MaxTurns` | `6` | Maximum model requests per task, from 1 to 20. The last request is reserved for the answer. |
| `SimpleAgent__MaxTokens` | Unset | Positive cumulative reported token allowance per task. Exhaustion stops new calls and tools. Missing usage fails a metered run. An in-flight response can exceed the threshold. |
| `SimpleAgent__TimeoutSeconds` | `120` | Deadline for each Responses or transcription request, including the response body, from 1 to 600 seconds. |

The model sees how many turns remain, including the current request, and can answer early. On the final turn it receives the preceding tool results and answers with all tools disabled. With `SimpleAgent__MaxTurns=1`, it answers the original question directly. The GAIA batch request cap is separate.

For `gpt-5.4-mini`, the agent requests low reasoning effort from the third turn or when a checkpoint is outstanding. It requests medium effort on those turns when tables from multiple files are available to `data_query`. Reasoning shares the existing output token limit and may increase cost and latency. Other model IDs retain their own defaults.

With the Responses API, research turns allow up to 1,024 output tokens. See the [tool reference](tool-reference.md) for hosted search limits. The footer sums Responses API token usage. Audio transcription is billed separately. Hosted tool fees can apply separately. [Default model capabilities](https://developers.openai.com/api/docs/models/gpt-5.4-mini) · [OpenAI API pricing](https://developers.openai.com/api/docs/pricing)

| Exit code | Meaning |
| --- | --- |
| `0` | Answer delivered, demo completed or help displayed. |
| `1` | Run failure, such as a timeout, unreadable file, interrupted stream, API error or exhausted turn limit. |
| `2` | Invalid arguments or settings, including a missing key. |
| `3` | Research paused at a checkpoint. |
| `130` | User cancellation. |

An HTTP 401 points to the key. An HTTP 429 points to quota or rate limits. A truncated stream or incomplete response fails the run.
Model requests are never automatically resubmitted. With at least five requests in 30 seconds, an 80% transient
failure rate pauses the shared model connection for 15 seconds. Each host has its own circuit.
Public document and Wikidata reads can retry once after HTTP 429, 502, 503 or 504 within the original timeout.
The same connection checks apply to both attempts. MCP operations and report writes have no automatic retries.
