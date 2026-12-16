# Pausing and resuming CLI research

[README](../Readme.md) · [Journal](../src/SimpleAgent/Durability/FileRunJournal.cs) · [Integration tests](../tests/SimpleAgent.Tests/Integration/DurableRunTests.cs)

Choose a new checkpoint name when starting a task. Keep the same question, model, tool configuration,
report path, clarification mode and permissions when resuming. Names contain 1–64 ASCII letters, digits,
underscores or hyphens. The example uses a live Responses model and can incur charges.

```powershell
$question = 'Use the calculator for 18 times 37 and explain the result.'
dotnet run --project src/SimpleAgent -- ask --no-web --checkpoint quote --pause-after 1 $question
dotnet run --project src/SimpleAgent -- ask --no-web --resume quote $question
```

`--pause-after N` counts completed model turns from the beginning of the task. The harness completes
pending tool work and stops before requesting another turn. If the task finishes earlier, the command
returns its answer normally. Remove the flag or increase N to continue. Exit code 3 indicates a deliberate
pause. Ctrl+C cancels work and normally returns 130. The last saved checkpoint remains available.

For interactive review, include `--clarify` on both invocations. Type `pause` instead of `yes` at an
approval prompt. The model response is already saved. Resuming presents the pending decision again.
A previous approval does not grant consent for another operation. The CLI reconnects configured MCP
servers before comparing their exposed tool definitions. Checkpoints never store a live connection.

## What recovery does

1. A process holds an exclusive lock for the named task. The journal compares a fingerprint of the
   question, model, relevant options, report path, MCP configuration file and tool definitions.
   Keep the same provider account and external server identities. Changes in environment-expanded
   secrets or remote server state cannot be detected from the configuration file.
2. Each completed provider turn is written before dispatch. The journal also saves tool output,
   errors, refusals, citations, usage and hosted search outcomes. A flushed temporary file replaces
   the previous snapshot. On restart, the harness reconstructs the original sequence from these
   receipts without repeating completed model or tool calls. The timeline includes restored steps.
   Step-specific presentation data such as calculator formatting can be absent on replay.
3. Before an external tool call or report write, the journal records the pending call ID.
   If a crash leaves that marker without a receipt, resume stops. Check the external system before
   starting a fresh task. There is no automatic retry for an uncertain external effect.
   A report already published by the task must still match its saved SHA-256 digest.
4. Saved usage and tool attempts count against the original limits. A model request interrupted before
   its completed response reached disk may need to run again and can incur an additional charge.
   A completed task can be reopened without further model requests. Remote continuation IDs still
   depend on the provider retaining that conversation.

## Scope and storage

Checkpoints support CLI `ask` on the default Responses provider and `chatgpt` via Codex with hosted search, arithmetic,
unit conversion, date math, clarification, MCP and Markdown report export. Local web readers, browser state,
attachments, explicit memory, named research sessions and Chat Completions are outside this mode.
Use ordinary `ask` for those features. `plan --session` has its own local storage.

Codex checks the signed-in account and model before replaying any saved turn, even for a completed run.
If you omit `SimpleAgent__CodexModel`, the CLI looks up the default in the Codex model catalog and uses
that model for the run. If the default changes, set the original model explicitly to resume.
Changing `SimpleAgent__Model` only affects API checkpoints. Older Codex checkpoints lack a verified
model and require a fresh run with a new name. Check for any previous external effects before restarting.

Each checkpoint is an unencrypted JSON file under the user's local application data directory.
Responses uses `SimpleAgent/runs/run-NAME.json` and Codex uses `SimpleAgent/runs/codex-NAME.json`.
The limit is 8 MiB per file. Question and settings are fingerprinted. Tool
arguments, results, model text and provider IDs can contain sensitive data. The checksum detects
accidental changes and does not authenticate a file. Use only your own trusted checkpoints.
After the process stops, remove the named file and its adjacent lock file when you no longer need them.
Deleting a checkpoint does not undo external actions.
