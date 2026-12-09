# SimpleAgent

A .NET 10 console agent for short research, document lookup and arithmetic tasks. Give it a question and watch the execution trace grow as OpenAI opens a response, searches the web, calls a local tool and uses the result. Each run ends with the answer, cited sources, elapsed time and reported token usage.

![Animated terminal recording of the offline demo, from a Mars moons search through a calculator call to the answer of 24 prints.](docs/run-inspector.gif)

## Try the inspector

Install the .NET 10 SDK and run these commands from the repository root. The first run restores packages from NuGet.

```sh
dotnet run --project src/SimpleAgent -- demo
```

The example asks how many prints a gallery needs for 12 portraits of each Martian moon. The demo replays two bundled Responses event streams, runs the actual decimal calculator and checks its result before releasing the second response. An interactive terminal plays back the search events at a readable pace. The demo works without an API account or network access after restore. [NASA’s Mars moons reference](https://science.nasa.gov/mars/moons/)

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

## Tool calls in action

Run these examples from the repository root after setting your API key. The screenshots replay excerpts from two live runs recorded with v0.1.0. Response and call IDs are shortened for readability.

### Find a source with web search

```sh
dotnet run --project src/SimpleAgent -- ask "Search NASA's Mars moons page. Name the two moons and cite the source in one sentence."
```

The `Web search` rows show the hosted search starting and completing. The answer names **Phobos and Deimos** and cites NASA. The footer reports `0 local calls` because OpenAI hosted the search. [NASA’s Mars moons reference](https://science.nasa.gov/mars/moons/)

![Web search starts and completes, followed by the answer naming Phobos and Deimos and a NASA source URL.](docs/web-search.png)

### Read a CSV and calculate a difference

```sh
dotnet run --project src/SimpleAgent -- ask --file examples/observations.csv --no-web "Read the CSV. Using the calculator, subtract North's accepted count from East's. Return the number only."
```

The `read_file` result shows 24 accepted observations for East and 18 for North. On the next turn, `calculator` receives the `subtract` operation with those two operands and returns **6**. [Sample CSV](examples/observations.csv)

![The file reader returns the station counts. The local calculator then receives subtract, 24 and 18, and returns 6.](docs/csv-calculator.png)

You can also ask a standalone arithmetic question.

```sh
dotnet run --project src/SimpleAgent -- ask --no-web "What is 17.5 percent of 240?"
```

The expected answer is **42**. The `Calculator` row below the answer shows whether the local tool ran. These are original, GAIA Level 1–style exercises in finding evidence and applying a small calculation. An official GAIA benchmark score has not been measured. [GAIA benchmark paper](https://arxiv.org/abs/2311.12983)

## Commands and tools

| Command or flag | Behavior |
| --- | --- |
| `demo` | Runs the fixed offline example through the same HTTP response parser, tool dispatcher and terminal renderer as a live task. |
| `ask "question"` | Starts a fresh live session. OpenAI chooses among the tools advertised for this run. |
| `--file path` | Makes one UTF-8 text document available to `read_file`. Accepts plain text, CSV, Markdown or JSON up to 32 KiB. |
| `--no-web` | Removes hosted web search from the live toolbox. |
| `--plain` | Disables color, animation and replay pacing. Redirecting standard output or setting `NO_COLOR` also enables plain mode. |
| `--help` | Prints usage and exits. Running without arguments also shows help. |
| `Ctrl+C` | Cancels the active run and its in-flight request. |

**Web search** runs on OpenAI. The timeline shows the provider's start, search and completion events, followed by the search action when supplied. The answer preserves inline citations and lists the source titles and URLs returned by the API. [OpenAI web search](https://developers.openai.com/api/docs/guides/tools-web-search)

**Calculator** takes an operation (`add`, `subtract`, `multiply`, `divide`) and two .NET decimal operands. Invalid input, overflow and division by zero return a tool error that the model can correct on a subsequent turn.

**File reader** snapshots the user-selected file before the first turn and advertises its basename. The function takes no path argument. Calling it sends the full validated text back to the model. The trace shows up to 180 characters of each argument or result preview. PDF, Office, image and audio attachments are outside this release's scope.

## Reading the timeline

`Available tools` lists the tools offered to the model. Below `Model answer`, each `Calculator` row shows an operation the local calculator actually executed, such as `4 × 2 = 8`, or a failed attempt. `Calculator  Not called` means the model returned its answer without invoking the local calculator, even if its answer contains an equation.

The left column measures seconds from the start of the trace. A diamond opens a model turn or local function. Indented rows show the observed events, arguments and results. Model rows carry response IDs and request durations. Function rows carry call IDs so a result can be matched to the request that produced it. The terminal keeps completed rows visible while a spinner marks the active request.

One task can span several model turns. On each turn the client posts to `https://api.openai.com/v1/responses` with streaming enabled. It reads server-sent events until a terminal event arrives. For a completed response containing local function calls, it executes each call and posts the outputs together with their original `call_id` values and `previous_response_id`. When the response contains an answer and no pending calls, the run ends. [Function calling](https://developers.openai.com/api/docs/guides/function-calling) · [Streaming events](https://developers.openai.com/api/docs/guides/streaming-responses)

Live requests set `store: true` so OpenAI can continue the previous response. The question, any invoked file contents and subsequent tool outputs become part of the API session. The utility writes its trace to standard output. Redirect it to keep a local transcript. [OpenAI conversation state and storage](https://developers.openai.com/api/docs/guides/conversation-state)

## Configuration and limits

| Environment variable | Default | Meaning |
| --- | --- | --- |
| `OPENAI_API_KEY` | Required for `ask` | OpenAI project key. The demo uses an in-memory replay transport. |
| `SimpleAgent__Model` | `gpt-5.4-mini` | Responses model ID. Live runs need function calling and, when enabled, web search. |
| `SimpleAgent__MaxTurns` | `6` | Maximum model requests per task, from 1 to 20. The last response must contain the answer. |
| `SimpleAgent__TimeoutSeconds` | `120` | Deadline for each complete model turn, including its response stream, from 1 to 600 seconds. |

Each request allows up to 1,024 output tokens and one hosted tool call. The turn limit counts requests that return local functions as well as requests that return answers. Token totals come from the API's usage fields. Hosted tool fees can apply separately. [Default model capabilities](https://developers.openai.com/api/docs/models/gpt-5.4-mini) · [OpenAI API pricing](https://developers.openai.com/api/docs/pricing)

| Exit code | Meaning |
| --- | --- |
| `0` | Answer delivered, demo completed or help displayed. |
| `1` | Run failure, such as a timeout, unreadable file, interrupted stream, API error or exhausted turn limit. |
| `2` | Invalid arguments or settings, including a missing key. |
| `130` | User cancellation. |

An HTTP 401 points to the key. An HTTP 429 points to quota or rate limits. A truncated stream or incomplete response fails the run. The agent does not automatically resubmit failed requests.

## Build and verification

In Visual Studio 2026 with the .NET 10 SDK installed, open `SimpleAgent.slnx` and choose **Build → Rebuild Solution**. The first build restores the compiler API package for the repository analyzer along with the application dependencies.

```sh
dotnet build SimpleAgent.slnx -c Release
dotnet test SimpleAgent.slnx -c Release --no-build
pwsh -NoProfile -File build/verify-rules.ps1
dotnet publish src/SimpleAgent -c Release -o ./bin/publish
dotnet ./bin/publish/SimpleAgent.dll demo
```

In a Visual Studio Developer PowerShell, run `./build/verify-rules.ps1 -MSBuildPath (Get-Command MSBuild.exe).Source` to exercise the same compiler checks with Visual Studio's MSBuild.

The published application is framework-dependent and runs with the .NET 10 runtime. The test suite uses an in-memory HTTP transport. It covers streamed responses, continuation IDs, multiple function calls, tool recovery, cancellation, limits, attachment validation, arithmetic, API failures and the offline replay.

Two live smoke tasks were verified for v0.1.0 using `gpt-5.4-mini`.

| Task | Observed tool path | Answer | Model turns | Reported tokens |
| --- | --- | --- | ---: | ---: |
| Compare East and North in the sample CSV | File reader → calculator | 6 | 3 | 706 |
| Look up the names of Mars’s moons | One hosted web search | Phobos and Deimos, with a NASA citation | 1 | 8,873 |

### Code layout

| Location | Responsibility |
| --- | --- |
| `src/SimpleAgent/Hosting` | Command parsing, DI, configuration binding and startup validation. |
| `src/SimpleAgent/Execution` | Turn loop, correlation of calls and outputs, and run limits. |
| `src/SimpleAgent/OpenAI` | Responses request, SSE decoding, visible output and citation extraction. |
| `src/SimpleAgent/Tools` | Tool schemas, calculator and document snapshot. |
| `src/SimpleAgent/Terminal` | Spectre.Console timeline, live status and answer rendering. |
| `src/SimpleAgent/Demo` | Embedded, synthetic SSE fixtures and offline HTTP handler. |
| `build/AgentRules` | Shared Roslyn diagnostics targeting .NET Standard 2.0 with a private compiler API package reference. |
| `tests/SimpleAgent.Tests` | xUnit tests for the agent, transport and tools. |

The Generic Host reads raw configuration in `Hosting/Composition.cs`, validates it on startup and supplies required `IOptions<AgentOptions>` dependencies. Shared MSBuild imports enable XML documentation and attach error-level Roslyn checks. The documentation checks cover handwritten types of every visibility and public methods, including those on internal types. They check summaries or inherited contracts, parameter names, indentation, line length and multiline XML tag layout. Test projects opt out of documentation after MSBuild evaluates `IsTestProject`.

Additional diagnostics check raw configuration access, logger dependencies and guards, method and field order, and unnamed behavioral literals. The analyzer bootstraps itself so its own source receives the checks. The PowerShell verification script compiles temporary ordinary and test projects to exercise the actual build rules.

## Release history

**v0.1.3** adds illustrated command examples for hosted web search, CSV reading and local arithmetic. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.1.3)

**v0.1.2** shows the local calculator's actual operations alongside the model answer. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.1.2)

**v0.1.1** fixes the Visual Studio build of the shared analyzer. Both the IDE and the .NET CLI resolve the same Roslyn API from NuGet. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.1.1)

**v0.1.0** introduces the live run inspector, OpenAI web search, local arithmetic, text attachments and the offline portfolio demo. The implementation branch is `feature/observable-console-agent`. Releases use a merge commit on `main` and an annotated SemVer tag on that commit. [Tagged source](https://github.com/ntulenev/SimpleAgent/tree/v0.1.0)
