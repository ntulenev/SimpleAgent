# Get started

[README](../Readme.md) · [Tool guide](agent-tools.md) · [CLI reference](cli-reference.md)

## Run the desktop app or CLI

To try the features shown in the [README](../Readme.md), install the [.NET 10 SDK](../global.json)
and run a command from the repository root. The first run restores packages from NuGet.

| Interface | Command | What opens |
| --- | --- | --- |
| **SealBot** on Windows | `dotnet run --project src/SealBot` | Desktop chat with local history, attachments, a context inspector and optional memory profiles. |
| **SimpleAgent CLI** | `dotnet run --project src/SimpleAgent -- demo` | A scripted [offline demo](#try-the-inspector) with live local tool execution. |

For a live session, [sign in with ChatGPT via Codex](sealbot.md#chatgpt-via-codex),
[set an OpenAI API key](#ask-a-live-question) or [configure another endpoint](providers.md).

To ask about the sample CSV from a terminal after signing in with ChatGPT, run

```sh
dotnet run --project src/SimpleAgent -- chatgpt "Count orders" --file examples/data-query/orders.csv
```

## Windows x64 download

Check the [release assets](https://github.com/ntulenev/SimpleAgent/releases) for a Windows build.
Compare the archive version with the [change log](../CHANGELOG.md). Older builds may lack the
context inspector or memory commands. For framework-dependent archives, SealBot requires the
.NET 10 Windows Desktop Runtime and the CLI requires the .NET 10 Runtime.

1. Download the ZIP and its matching `SHA256SUMS.txt`. Compare the entry for your ZIP with
   `Get-FileHash .\*.zip -Algorithm SHA256` in PowerShell.
2. Extract each archive into its own folder, including `.playwright`. Start `SealBot.exe`
   or run `.\SimpleAgent.exe demo --plain` in the CLI folder.

Before upgrading, close SealBot, stop the worker and back up your local data and job store.
Opening older [chat histories](sealbot.md#context-inspector-and-restart) can upgrade their schema.
Keep the previous binaries and matching backup together for rollback.

## Try a conversation in SealBot

1. Attach [orders.csv](../examples/data-query/orders.csv) and ask “How many orders are there per month?”
   If you want to use the file after restarting, allow SealBot to keep a local copy.
2. Type “Which month had the most orders?” in the composer. Before sending, open **Context**,
   select the first exchange and choose **Pin / unpin**. Select **Preview next request** to
   inspect the draft and the pinned exchange. Close the inspector to send your question.
3. Press **Ctrl+H** to [reopen the conversation](sealbot.md#local-chat-history). Use **Branch**
   beside an answer to try another question while keeping the original thread.
4. To reuse a preference across chats, open **Manage memory** and [activate a profile](memory.md#sealbot).
   Changing profiles starts a new chat. A note you approve stays in that profile until you remove it.

## Try the inspector

The live CLI trace shows each model request, the tools it calls and the evidence they return. Each run ends with the answer, cited sources, elapsed time and reported token usage.

Run the demo from the repository root.

```sh
dotnet run --project src/SimpleAgent -- demo
```

The example asks how many prints a gallery needs for 12 portraits of each Martian moon. The demo replays two bundled Responses event streams, runs the actual decimal calculator and checks its result before releasing the second response. An interactive terminal plays back the search events at a readable pace. The demo works without an API account or network access after restore. [NASA’s Mars moons reference](https://science.nasa.gov/mars/moons/)

![Animated terminal recording of the offline demo, from a Mars moons search through a calculator call to the answer of 24 prints.](run-inspector.gif)

## Ask a live question

Set `OPENAI_API_KEY` in the current shell using a project key with Responses API access. Live runs use the configured OpenAI account. [OpenAI developer quickstart](https://developers.openai.com/api/docs/quickstart)

**PowerShell 7**

```powershell
$env:OPENAI_API_KEY = Read-Host "OpenAI API key" -MaskInput
```

**Bash**

```bash
read -rsp 'OpenAI API key: ' OPENAI_API_KEY
echo
export OPENAI_API_KEY
```

Run a live question from the same shell.

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/observations.csv --no-web "Compare East and North."
```

For other endpoints, see [model providers](providers.md). For more examples, see the [tool guide](agent-tools.md).

### Let the agent ask for clarification

Pass `--clarify` to let the agent ask one focused question if it needs a decision or a source it could not find.

The same flag enables interactive MCP approvals in the CLI. SealBot uses the chat input.
An MCP call requires confirmation unless the server marks it read-only without a destructive hint.
Set `"requireApproval": true` inside a server entry to confirm **every** call, including reads.
Server annotations are advisory. Connect only to trusted servers and restrict their allowed tools.
Review the tool name and arguments, then type `yes` to authorize that single invocation.
Other replies, end of input and runs without a channel deny the operation. Only the decision reaches the model.
The terminal shows the question and reads one line from stdin. The next model turn receives your reply
and continues the original task with the evidence it already collected.

```powershell
dotnet run --project src/SimpleAgent -- ask --no-web --clarify "I need one net sales figure from the annual report for my form. The 2023 report lists 180 and the 2024 report lists 240. I can tell you which year the form requires."
```

Reply `2024` to select the second report and get `240`. Press Enter to skip, or Ctrl+C to cancel. A skipped reply or
closed stdin is reported to the model as unavailable input. The option applies to `ask` and uses the
same model-turn budget. Recordings show the question and whether a reply was received. The final answer
can include information from your reply.
