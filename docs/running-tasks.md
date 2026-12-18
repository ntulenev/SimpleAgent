# Planning, sessions and reports

[README](../Readme.md) · [Getting started](getting-started.md) · [Tool guide](agent-tools.md) · [CLI reference](cli-reference.md)

- [Plan a task](#plan-a-task)
- [Durable tasks](#durable-tasks)
- [Named sessions](#named-sessions)
- [Export and replay an ECB trip budget](#export-and-replay-an-ecb-trip-budget)

For a plan that executes and saves each result, see [Autonomous tasks](autonomous-tasks.md).

## Plan a task

```powershell
dotnet run --project src/SimpleAgent -- plan "Plan a weekend migration of a .NET service. Include rollback checks."
```

`plan` uses OpenAI and a fresh Microsoft Harness session by default. The model can organize intermediate steps
with the built-in todo tools. It has no access to the web, local files or MCP. The CLI prints the final
plan. The command uses the same `SimpleAgent__MaxTurns` limit as research.

Use an explicit name to keep a local planner session across processes.

```powershell
dotnet run --project src/SimpleAgent -- plan --session release "Plan our service migration."
dotnet run --project src/SimpleAgent -- plan --session release "Add rollback criteria to that plan."
```

**Local privacy.** Named plans store the serialized `AgentSession` with message history and provider state,
including planning tools, as unencrypted JSON in the user profile. On Windows the example writes
`%LOCALAPPDATA%\SimpleAgent\sessions\responses\plan-v1-release.json`. Codex stores the same name under
`sessions/codex/<account-hash>/` and compatible endpoints use `sessions/chat/<endpoint-hash>/`.
Switching back to the original account restores its plan. Only successful answers replace the checkpoint.
Use one writer per name. Delete the file to reset. Loading a session resends retained history to the model.
Sessions have an 8 MiB disk limit. A planner session and a research session can have the same name independently.

**Upgrading to 3.1.** Earlier builds shared `sessions/plan-v1-NAME.json` across providers. SimpleAgent leaves
these files untouched and starts a fresh plan in each provider directory. To reuse an old plan, review its
contents first. Copy it under a new name such as `plan-v1-reviewed.json` in the intended provider directory
only if every message can be shared with that provider and account. Then use `--session reviewed`.

The planner sends the current history with each request and sets `store: false`. Harness can remove
older tool results and draft text when the history grows. The runner retains the original goal.
For research across restarts, see [named sessions](#named-sessions).

## Durable tasks

Use `ask --checkpoint NAME` to journal a Responses research task across restarts. Repeat the same
question and options with `--resume NAME` to rebuild completed turns and continue pending work.
See [pause, resume and effect handling](durable-execution.md) for limits and examples.

## Named sessions

```powershell
dotnet run --project src/SimpleAgent -- ask --session trip --no-web "My train leaves at 10 AM."
dotnet run --project src/SimpleAgent -- ask --session trip --no-web "When should I arrive to be 20 minutes early?"
```

Choose the state you want to carry forward.

| Goal | Mechanism |
| --- | --- |
| Ask a follow-up on the same provider thread | Use the same `--session NAME` with a provider that supports stored responses. |
| Use preferences in an independent question | Add [profile notes](memory.md#cli) and pass `--memory PROFILE` to `ask`. |
| Reopen or branch from a visible transcript | Use [SealBot history](sealbot.md#local-chat-history). Reopened and temporary chats bypass the named provider pointer. |
| Continue interrupted tool work | Use a [checkpoint](durable-execution.md). It cannot be combined with `--session` or `--memory`. |

SealBot reads `SimpleAgent__SessionName` on startup. The CLI requires an explicit `--session`.
Use 1–64 ASCII letters, digits, underscores or hyphens. Both hosts share the same per-user namespace.
Use one writer per name. The last successful save wins. GAIA and demo runs stay isolated.

For stored Responses sessions, the named session file contains only the provider response ID. On Windows it lives in
`%LOCALAPPDATA%\SimpleAgent\sessions\v1-trip.txt` for the example above. Reattach files and reconnect MCP
after a restart. Previous messages and tool results may still be visible to the provider.
Delete the session file or start a new conversation in SealBot to forget the pointer locally.
Provider retention and account access determine whether an old ID still works.

## Export and replay an ECB trip budget

Give `ask` a new Markdown filename with `--out`. This makes the local `write_report` function available to the model. The trace shows the call and a receipt with the filename and UTF-8 byte count. The model supplies the content. The command line selects the destination. Reports are limited to 32 KiB and published atomically in an existing directory. Choose a fresh filename for each run.

```sh
dotnet run --project src/SimpleAgent -- ask --out trip-budget.md --record run.jsonl "I have 375 EUR for a trip to Japan. Look up the latest published EUR/JPY reference rate on the ECB website. Use the local calculator for the conversion, then save a short Markdown report with the rate date, exact amount and ECB source URL. Summarize the result in one sentence."
```

Replay the bundled recording from the repository root, even on a machine without an API key. To replay your own run, replace the example path with `run.jsonl`.

```sh
dotnet run --project src/SimpleAgent -- replay examples/ecb-trip/run.jsonl
```

In the recorded run, hosted web search found the ECB reference rate for **8 December 2026**. The local calculator multiplied 375 by 174.25 and returned **65,343.75 JPY**. Then `write_report` saved the 320-byte Markdown report with the dated rate and source. The live run used one hosted search, two local calls and 25,964 reported tokens across three model requests. [Exported report](../examples/ecb-trip/trip-budget.md) · [ECB yen rate history](https://www.ecb.europa.eu/stats/policy_and_exchange_rates/euro_reference_exchange_rates/html/eurofxref-graph-jpy.en.html)

![Offline console replay of the ECB lookup, calculator arguments and result, Markdown export receipt and recorded token total.](ecb-trip-replay.png)

`--record` saves a completed run to a fresh UTF-8 JSONL file, up to 4 MiB. It records the question, model name, timestamps, displayed tool arguments and result previews, final answer, source links and original usage. Tool previews are capped at 180 characters plus the truncation marker. Share the file only if you intend to share that visible content. The recording format omits HTTP headers and image payloads. [Example recording](../examples/ecb-trip/run.jsonl)

Playback reads only the recording and renders the events in order. It works offline after the initial restore or publish. Interactive playback shortens long pauses and keeps the original timestamps on screen. Use `--plain` for immediate text output. The footer shows the original run’s totals. Playback makes zero API requests and leaves the exported report untouched.
