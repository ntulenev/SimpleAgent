# SimpleAgent

**SimpleAgent** is a .NET 10 research agent built with Microsoft Agent Framework. Ask it to
compare spreadsheets, check a calculation against source documents or research a question on the web.
The CLI and **SealBot**, its Windows desktop app, share the same agent and tools.

[Get started](docs/getting-started.md) · [SealBot guide](docs/sealbot.md) · [CLI reference](docs/cli-reference.md) · [How the agent works](docs/how-the-agent-works.md) · [Release history](CHANGELOG.md) · [Downloads](https://github.com/ntulenev/SimpleAgent/releases)

## Try it from source

With the .NET 10 SDK installed, run the offline demo from the repository root.
It replays a search and runs the calculator locally. No API key is required.

```sh
dotnet run --project src/SimpleAgent -- demo
```

On Windows, run `dotnet run --project src/SealBot` and [sign in with ChatGPT](docs/sealbot.md#chatgpt-via-codex)
or [configure a provider](docs/providers.md). Try attaching [orders.csv](examples/data-query/orders.csv)
and asking “Show the number of orders per month as a bar chart.”

## Conversation context and long-term memory

| [Pin an exchange in Context](docs/sealbot.md#compact-and-pin) | [Review long-term memory](docs/memory.md) |
| --- | --- |
| [![The context inspector keeps the April filter pinned and previews the local reference for the next question.](docs/sealbot-context.png)](docs/sealbot-context.png) | [![The travel profile shows four note categories and the chat exchange that supplied the selected fact.](docs/sealbot-memory.png)](docs/sealbot-memory.png) |
| **For this chat** · Pin an exchange about a reporting period to keep the question and answer in full. Preview the next local reference or send `/compact` to shorten it without changing the transcript. | **For future chats** · Activate a `travel` profile and try “I prefer trains for trips under four hours.” Choose **Review memory** to edit and confirm the note. The CLI can use the same profile with `ask --memory travel`. |

SealBot can [compact long conversations automatically](docs/context.md#automatic-compaction-in-sealbot).
The **Context** meter estimates request size. **Trace** shows the usage the provider reports.
[See what compaction retains](docs/context-benchmarks.md).

Memory starts off by default. **Find related** ranks notes by shared words and optional
[local embeddings](docs/memory.md#semantic-recall). Notes are stored unencrypted on this device.
Up to four matches can go to the chat provider, even in a temporary chat with a profile active.

## SealBot for Windows

Press **Ctrl+H** to [search and reopen local conversations](docs/sealbot.md#local-chat-history).
SealBot saves completed exchanges on this device by default. Choose **Temporary chat** to skip saving.
You can keep local copies of attachments to continue working with them after restarting SealBot.
Use [**Edit question**, **Regenerate** or **Branch**](docs/sealbot.md#branch-from-a-saved-answer)
to try another approach while keeping the original conversation.

| Reopen a pinned chat | Search titles and messages |
| --- | --- |
| [![SealBot shows a pinned chat about orders by customer in light mode.](docs/sealbot-history.png)](docs/sealbot-history.png) | [![SealBot finds three chats matching “orders” in dark mode.](docs/sealbot-history-search.png)](docs/sealbot-history-search.png) |

Attach files, ask a follow-up question and switch between **Answer**, **Activity** and **Trace** to see how SealBot reached its answer. The desktop app can turn results into charts, timelines and illustrated cards.

| Monthly orders from a saved CSV | Sample forecast for Berlin |
| --- | --- |
| [![SealBot restores orders.csv and shows monthly order counts from January to July in dark mode.](docs/sealbot-csv-chart.png)](docs/sealbot-csv-chart.png) | [![SealBot shows a three-day forecast in light mode.](docs/sealbot-weather.png)](docs/sealbot-weather.png) |

## Choose a research mode

Select **Single**, **Auto**, **Workflow** or **Team** beside **Attach**. [See routing rules and CLI flags](docs/routing.md).

[![Single uses one agent. Auto routes locally. Workflow checks evidence. Team adds independent review.](docs/research-modes.svg)](docs/routing.md)

## Research workspace

In SealBot, open **Local history → Research workspace** to group conversations into projects.
Link a chat, save findings and open questions, then inspect the sources behind each answer.
Opt in to retain library evidence before asking. Project memory stays local until you approve
sharing it. [Export a research report](docs/workspace.md) to Markdown, DOCX or PDF.

## Search a document collection

In SealBot, open **Library** and choose **Add folder** to [index local documents](docs/library.md#indexed-libraries).
Preview matches before asking a question. Expand a retrieved passage below an answer to check
the original wording and location. [Agentic retrieval](docs/library.md#agentic-retrieval) lets
SealBot refine a query, follow a reference to another document and check quotes. Below a live
answer, **Library activity** shows the steps and estimated tool cost. Compare citations with
the retrieved passages and check for conflicting values.

[![SealBot searches an indexed travel handbook and finds the rail reimbursement rule.](docs/sealbot-index.png)](docs/library.md#indexed-libraries)

The text index works offline. Optional loopback embeddings add semantic matches. Indexing stores
extracted text unencrypted on this device. Choose a folder you are comfortable sharing with the agent.

## Connect MCP and add Skills

| [MCP · Connect a tool server](docs/mcp.md#connect-mcp-tools) | [Skills · Activate a skill in Library](docs/library.md#try-it-with-the-repository) |
| --- | --- |
| [![Connect the local research server and inspect its three tools.](docs/sealbot-mcp.gif)](docs/sealbot-mcp.gif) | [![Preview the evidence-audit skill and activate the Audit library.](docs/sealbot-skills.gif)](docs/sealbot-skills.gif) |

## Watch the agent work

The **SimpleAgent CLI** shows each model turn, tool call and source. Record a run to replay it offline, compare two runs or evaluate a set of questions against reference answers.

| SealBot · [Join two CSV files](docs/sealbot.md#compare-two-csv-files) | CLI · [Replay a search and calculation](docs/getting-started.md#try-the-inspector) |
| --- | --- |
| [![SealBot joins the duty roster with the employee directory and plots weekend shifts by department.](docs/sealbot-desktop.gif)](docs/sealbot-desktop.gif) | [![The terminal demo looks up the moons of Mars and calculates the number of prints for a gallery.](docs/run-inspector.gif)](docs/run-inspector.gif) |

Both demos run local tools with prerecorded or scripted model responses.

## Deep Research

Open SealBot’s **Agent dashboard → New task → Deep Research**. Give the agent a goal,
scope and completion criteria. Review the proposed questions before running the plan.

Enable **Use a specialist team** to assign independent questions to different workers.
Open **Team** before approval to check roles, models and dependencies, then follow tool calls,
token usage and accepted findings. [Specialist teams](docs/agent-teams.md) explains context
boundaries, per-worker limits, optional API routes and the offline comparison.

For example, compare two suppliers’ quotes using the same volume and delivery date.
Attach the quotes, specify which fees to include and ask for a recommendation with missing
terms called out. Inspect supporting excerpts and price differences in the dashboard.
A separate evidence review runs before the agent writes the [report with citations](docs/deep-research.md).

In **Quality**, open a source ID to compare a claim with the recorded excerpt. Review the
evidence strength and outstanding questions before exporting. A [final critique](docs/research-quality.md)
checks the written report. You can allow one revision and a second critique within the task budget.

<a name="trace-a-saved-task-back-to-its-sources"></a>

## Verify and schedule saved tasks

In this example, **Adaptive** chooses to check a rental log and an Excel price list in parallel. Follow the links in SealBot’s [Agent dashboard](docs/autonomous-tasks.md#agent-dashboard) to verify the total of **39 kayaks × 195 cents = 7,605 cents**.

**Automations** lets you schedule a reviewed plan before its first step. Choose a UTC start time, priority and frequency (once, daily or weekly). The separate [worker](docs/autonomous-tasks.md#schedule-worker) runs it even when SealBot is closed.

| [Adaptive · Trace a saved task back to its sources](docs/routing.md#adaptive-saved-tasks) | [Automations · Schedule a weekly Berlin events roundup](docs/autonomous-tasks.md#agent-dashboard) |
| --- | --- |
| [![Open a rental report, inspect the original log entry and check the calculation.](docs/sealbot-adaptive.gif)](docs/sealbot-adaptive.gif) | [![Review the Berlin events plan, select weekly and see the next run at 08:00 UTC.](docs/sealbot-automations.gif)](docs/sealbot-automations.gif) |

## Documentation

| Topic | Guides |
| --- | --- |
| Continue a conversation | [Chat history and attachments](docs/sealbot.md#local-chat-history) · [Context inspector](docs/sealbot.md#context-inspector-and-restart) · [Long-term memory](docs/memory.md) |
| Run a task | [Research modes](docs/routing.md) · [Planning and sessions](docs/running-tasks.md) · [Autonomous tasks](docs/autonomous-tasks.md) · [Dashboard](docs/autonomous-tasks.md#agent-dashboard) · [Checkpoints](docs/durable-execution.md) · [Evidence workflows](docs/workflows.md) |
| Explore tools | [SealBot Library](docs/library.md) · [Agent Skills](docs/skills.md) · [Examples](docs/agent-tools.md) · [Tool reference](docs/tool-reference.md) · [MCP servers](docs/mcp.md) · [Permissions](docs/policies.md) |
| Configure the agent | [Providers](docs/providers.md) · [Settings and limits](docs/cli-reference.md#configuration-and-limits) · [Context budgets](docs/context.md) |
| Inspect and evaluate | [Context benchmarks](docs/context-benchmarks.md) · [Aspire and replay](docs/developer-experience.md) · [GAIA setup](docs/gaia.md) · [Benchmarks](docs/evaluation.md) · [Experimental team review](docs/team-review.md) · [Conflicting evidence](docs/conflicting-evidence.md) |
| Develop | [Contributing](CONTRIBUTING.md) · [Repository rules](AGENTS.md) · [Build and test](docs/build.md) · [Architecture](docs/architecture.md) · [Hand-written loop vs. Microsoft Agent Framework](docs/agent-framework.md) |
