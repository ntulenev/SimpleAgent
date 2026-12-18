# SimpleAgent

**SimpleAgent** is a .NET 10 research agent built with Microsoft Agent Framework. It can search the web, read documents, join spreadsheets and check calculations. The CLI and **SealBot**, its Windows desktop app, share the same agent and tools.

[Get started](docs/getting-started.md) · [How the agent works](docs/how-the-agent-works.md) · [SealBot guide](docs/sealbot.md) · [CLI reference](docs/cli-reference.md) · [Release history](CHANGELOG.md) · [Download 3.0 for Windows](https://github.com/ntulenev/SimpleAgent/releases/tag/v3.0.0)

## SealBot for Windows

Press **Ctrl+H** to [search and reopen local conversations](docs/sealbot.md#local-chat-history).
SealBot saves completed exchanges on this device by default. Choose **Temporary chat** to skip saving.
You can keep local copies of attachments to continue working with them after restarting SealBot.
Open **[Context](docs/sealbot.md#context-inspector-and-restart)** to pin exchanges, preview the next
local reference or compact a long chat. You can also send `/compact` without calling the model.
See the [offline context benchmarks](docs/context-benchmarks.md).

Use [**Edit question**, **Regenerate** or **Branch**](docs/sealbot.md#branch-from-a-saved-answer)
to try another approach while keeping the original conversation.

| Reopen a pinned chat | Search titles and messages |
| --- | --- |
| [![SealBot shows a pinned chat about orders by customer in light mode.](docs/sealbot-history.png)](docs/sealbot-history.png) | [![SealBot finds three chats matching “orders” in dark mode.](docs/sealbot-history-search.png)](docs/sealbot-history-search.png) |

Attach files, ask a follow-up question and switch between **Answer**, **Activity** and **Trace** to see how SealBot reached its answer. The desktop app can turn results into charts, timelines and illustrated cards.

| Monthly orders from a saved CSV | Sample forecast for Berlin |
| --- | --- |
| [![SealBot restores orders.csv and shows monthly order counts from January to July in dark mode.](docs/sealbot-csv-chart.png)](docs/sealbot-csv-chart.png) | [![SealBot shows a three-day forecast in light mode.](docs/sealbot-weather.png)](docs/sealbot-weather.png) |

To use the agent with your Codex allowance, [sign in with ChatGPT](docs/sealbot.md#chatgpt-via-codex)
in SealBot or run `dotnet run --project src/SimpleAgent -- chatgpt "Count orders" --file examples/data-query/orders.csv`.

## Choose a research mode

Select **Single**, **Auto**, **Workflow** or **Team** beside **Attach**. [See routing rules and CLI flags](docs/routing.md).

[![Single uses one agent. Auto routes locally. Workflow checks evidence. Team adds independent review.](docs/research-modes.svg)](docs/routing.md)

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
| Run a task | [Research modes](docs/routing.md) · [Planning and sessions](docs/running-tasks.md) · [Autonomous tasks](docs/autonomous-tasks.md) · [Dashboard](docs/autonomous-tasks.md#agent-dashboard) · [Checkpoints](docs/durable-execution.md) · [Long-term memory](docs/memory.md) · [Evidence workflows](docs/workflows.md) |
| Explore tools | [SealBot Library](docs/library.md) · [Agent Skills](docs/skills.md) · [Examples](docs/agent-tools.md) · [Tool reference](docs/tool-reference.md) · [MCP servers](docs/mcp.md) · [Permissions](docs/policies.md) |
| Configure the agent | [Providers](docs/providers.md) · [Settings and limits](docs/cli-reference.md#configuration-and-limits) · [Context budgets](docs/context.md) |
| Inspect and evaluate | [Aspire and replay](docs/developer-experience.md) · [GAIA setup](docs/gaia.md) · [Benchmarks](docs/evaluation.md) · [Experimental team review](docs/team-review.md) · [Conflicting evidence](docs/conflicting-evidence.md) |
| Develop | [Contributing](CONTRIBUTING.md) · [Repository rules](AGENTS.md) · [Build and test](docs/build.md) · [Architecture](docs/architecture.md) · [Hand-written loop vs. Microsoft Agent Framework](docs/agent-framework.md) |
