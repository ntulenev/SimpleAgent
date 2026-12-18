# Build, test and extend SimpleAgent

[README](../Readme.md) · [Getting started](getting-started.md) · [CLI reference](cli-reference.md)

## Build and verification

In Visual Studio 2026 with the .NET 10 SDK installed, open `SimpleAgent.slnx`, let the initial NuGet restore finish, then choose **Build → Rebuild Solution**. This restores the compiler API for the repository analyzer along with the application dependencies. For a fresh checkout built with `devenv.com /Rebuild`, run `dotnet restore SimpleAgent.slnx` first. Visual Studio's MSBuild also supports restore and rebuild together with `MSBuild.exe SimpleAgent.slnx -restore -t:Rebuild -p:Configuration=Release`. [NuGet package restore](https://learn.microsoft.com/en-us/nuget/consume-packages/package-restore)

```sh
dotnet build SimpleAgent.slnx -c Release
dotnet test SimpleAgent.slnx -c Release --no-build
pwsh -NoProfile -File build/verify-rules.ps1
dotnet publish src/SimpleAgent -c Release -o ./bin/publish
dotnet ./bin/publish/SimpleAgent.dll demo
```

In a Visual Studio Developer PowerShell, run `./build/verify-rules.ps1 -MSBuildPath (Get-Command MSBuild.exe).Source` to exercise the same compiler checks with Visual Studio's MSBuild.

The published application is framework-dependent and runs with the .NET 10 runtime. The test suite uses an in-memory HTTP transport. It covers streamed responses, continuation IDs, multiple function calls, tool recovery, cancellation, limits, attachment validation, arithmetic, API failures and the offline replay.

### Test coverage

Install the Chromium headless shell as shown in the [interactive page example](examples/web.md#select-a-sunday-timetable-or-open-a-yearly-sales-workbook), then run the offline suite with the same Coverlet settings used for the release. The test runner prints the path to a separate Cobertura XML report for each suite.

```sh
dotnet test SimpleAgent.slnx -c Release --settings tests/coverage.runsettings --results-directory ./obj/coverage
```

| Runtime code | Tests passed | Lines covered | Branches covered |
| --- | ---: | ---: | ---: |
| v0.1.3 baseline | 21 | 298 / 391 (76.2%) | 192 / 260 (73.8%) |
| v0.2.0 | 56 | 564 / 578 (97.6%) | 285 / 303 (94.1%) |
| v0.4.0 | 85 | 902 / 976 (92.4%) | 592 / 666 (88.9%) |
| v0.6.0 | 101 | 1,079 / 1,165 (92.6%) | 787 / 892 (88.2%) |
| v0.8.0 | 115 | 1,241 / 1,334 (93.0%) | 906 / 1,024 (88.5%) |
| v0.9.0 | 128 | 1,380 / 1,485 (92.9%) | 996 / 1,131 (88.1%) |
| v0.10.0 | 166 | 1,584 / 1,706 (92.8%) | 1,198 / 1,353 (88.5%) |
| v0.11.0 | 183 | 1,727 / 1,851 (93.3%) | 1,399 / 1,591 (87.9%) |
| v0.12.0 | 194 | 1,872 / 2,001 (93.6%) | 1,590 / 1,817 (87.5%) |
| v0.13.0 | 199 | 2,032 / 2,173 (93.5%) | 1,705 / 1,954 (87.3%) |
| v0.14.0 | 205 | 2,267 / 2,435 (93.1%) | 1,837 / 2,113 (86.9%) |
| v0.14.2 | 214 | 2,357 / 2,527 (93.3%) | 1,827 / 2,095 (87.2%) |
| v0.15.0 | 219 | 2,487 / 2,661 (93.5%) | 1,883 / 2,159 (87.2%) |
| v0.16.0 | 229 | 2,646 / 2,843 (93.1%) | 2,056 / 2,371 (86.7%) |
| v0.17.0 | 232 | 2,665 / 2,862 (93.1%) | 2,067 / 2,381 (86.8%) |
| v0.19.0 | 239 | 2,783 / 2,980 (93.4%) | 2,105 / 2,421 (86.9%) |
| v0.20.0 | 240 | 2,795 / 2,992 (93.4%) | 2,112 / 2,429 (86.9%) |
| v0.21.0 | 246 | 2,906 / 3,103 (93.7%) | 2,176 / 2,495 (87.2%) |
| v0.22.0 | 254 | 3,021 / 3,222 (93.8%) | 2,264 / 2,585 (87.6%) |
| v0.23.0 | 264 | 3,158 / 3,371 (93.7%) | 2,349 / 2,686 (87.5%) |
| v0.24.0 | 284 | 3,335 / 3,550 (93.9%) | 2,455 / 2,798 (87.7%) |
| v0.25.0 | 299 | 3,462 / 3,678 (94.1%) | 2,574 / 2,926 (88.0%) |
| v0.26.0 | 313 | 3,551 / 3,771 (94.2%) | 2,620 / 2,974 (88.1%) |
| v0.27.0 | 334 | 3,638 / 3,859 (94.3%) | 2,662 / 3,020 (88.1%) |
| v0.28.0 | 343 | 3,728 / 3,945 (94.5%) | 2,726 / 3,080 (88.5%) |
| v0.29.0 | 354 | 3,923 / 4,145 (94.6%) | 2,830 / 3,193 (88.6%) |
| v0.30.0 | 365 | 4,020 / 4,247 (94.7%) | 2,899 / 3,275 (88.5%) |
| v0.31.0 | 374 | 4,135 / 4,363 (94.8%) | 3,027 / 3,407 (88.8%) |
| v0.46.9 CLI and shared runtime | 452 | 4,808 / 5,036 (95.5%) | 3,338 / 3,746 (89.1%) |
| v0.47.0 CLI and shared runtime | 509 | 4,934 / 5,155 (95.7%) | 3,318 / 3,760 (88.2%) |

The desktop suite runs separately. In v0.47.0 all 147 desktop tests passed, covering 73.8% of lines and 76.0% of branches in the SealBot assembly.

| v0.4.0 layer | Lines | Branches |
| --- | ---: | ---: |
| Models | 98.7% | 91.0% |
| Logic | 100% | 100% |
| OpenAI adapter | 99.1% | 98.0% |
| Console host | 83.7% | 82.1% |

The measurement covers the shipped .NET runtime assemblies. The Python GAIA bridge was checked separately with JSONL and Parquet inputs. The contracts assembly contains only interfaces. The build-time Roslyn analyzer is exercised separately by `build/verify-rules.ps1`. The offline suite checks inter-layer dependencies, invalid model turns, tool result correlation, exact decimal arithmetic, duplicate citations, missing usage, per-turn deadlines, cancellation, interactive replay and CLI setup errors. Remaining gaps include process-level cancellation handling and replay error cleanup.

Two live smoke tasks were verified for v0.1.0 using `gpt-5.4-mini`.

| Task | Observed tool path | Answer | Model turns | Reported tokens |
| --- | --- | --- | ---: | ---: |
| Compare East and North in the sample CSV | File reader → calculator | 6 | 3 | 706 |
| Look up the names of Mars’s moons | One hosted web search | Phobos and Deimos, with a NASA citation | 1 | 8,873 |

### Architecture

Research and planning share an `IChatClient` pipeline. The [provider substitution test](../tests/SimpleAgent.Tests/OpenAI/ResearchProviderTests.cs) shows how to replace the provider.

The CLI and SealBot use the same agent through [shared host registration](../src/SimpleAgent.Hosting/Hosting/Composition.cs).
Each task gets a fresh `HarnessAgent` session, document catalog, operation limits and evidence history.
The harness runs tools sequentially and can resume the same session after a failed search or an unverified answer.
The [framework guide](agent-framework.md) explains how the harness and the task budget interact.
[Architecture and extension guide](architecture.md) covers the request path, service lifetimes and offline checks.

| Project | Responsibility |
| --- | --- |
| `SimpleAgent.Models` | Task snapshots, tool permissions, validated results, document values and usage totals |
| `SimpleAgent.Abstractions` | Contracts for model requests, agent runs, observers, tools and document readers |
| `SimpleAgent.Skills` | Standalone runner entry points, bounded local manifest reads and Agent Framework skill discovery |
| `SimpleAgent.Logic` | HarnessAgent configuration, session recovery, turn budgets, tool permissions and completion rules |
| `SimpleAgent.Presentation` | Versioned instructions for chat, terminal and evaluation responses |
| `SimpleAgent.OpenAI` | Request mapping, function schemas, HTTP, SSE decoding and transcription |
| `SimpleAgent.Tools` | Local function dispatch, argument validation and tool handlers |
| `SimpleAgent.Documents` | Format selection, bounded decoding, local OCR and worksheet SQL |
| `SimpleAgent.Web` | HTTP document retrieval, static and interactive pages, archives and Wikidata |
| `SimpleAgent.Mcp` | External connections, discovery, aliases and tool calls |
| `SimpleAgent.Hosting` | Common service registration, options and transport lifetime |
| `SimpleAgent` | Terminal, demo, replay, file output and GAIA batches |
| `SealBot` | Desktop conversation, native answer cards, theme and activity display |
| `SealBot.Performance` | Development-only [offline performance audit](sealbot-performance.md) for the WPF transcript |
| `ResearchMcp`, `ResearchMcp.Http` | Independent stdio and HTTP example servers |

Domain files are grouped under `Runs`, `Turns`, `Tools`, `Tables` and `Documents`. Each type enforces the rules it owns at construction.

- A model turn contains a visible answer or pending calls with unique IDs. `ResponseId` and `ToolCallId` are distinct types.
- A continuation requires exactly one output per original call. A recoverable tool error counts as an output. The runner stops at the turn limit before executing calls whose outputs it could never submit.
- A calculator success carries the decimal result and the equation produced by that same operation. The terminal reads the actual execution history when it displays calculator usage.
- The attachment factory checks the original byte count, strict UTF-8 decoding and embedded NULs. Both the model and the local tool use the same immutable snapshot.
- A model turn sees the document handles available when it starts. A download becomes readable on the next turn. Once downloads are present, PDF and table reads require an explicit handle such as `local` or `web1`.
- The final answer and the completed tool turns form one history. The result derives its turn count, citations, ordered local executions and token total from that history. Missing usage on any turn makes the total unknown.

The Generic Host binds `RunOptions` and `OpenAiOptions` in `Hosting/Composition.cs` and validates them on startup.
The CLI binds `CodexOptions` only for subscription commands. These share the timeout and context limits with
the API transport. Model and effort come from the Codex selection. SealBot can change the selection between turns.

## Roslyn diagnostics

See [AGENTS.md](../AGENTS.md) for the architecture and C# rules and
[CONTRIBUTING.md](../CONTRIBUTING.md#local-checks) for the local verification commands.

Shared MSBuild imports enable XML documentation and attach error-level Roslyn checks. The documentation checks cover handwritten types of every visibility and public methods, including those on internal types. They check summaries or inherited contracts, parameter names, indentation, line length and multiline XML tag layout. Test projects opt out of documentation after MSBuild evaluates `IsTestProject`.

The analyzer bootstraps itself so its own source receives the checks. [The verification script](../build/verify-rules.ps1) compiles temporary ordinary and test projects with the repository's MSBuild imports. It checks both accepted code and expected diagnostics.

| Rule | What the build checks |
| --- | --- |
| SAG001–003 | Summaries and parameter descriptions require text or a meaningful XML reference. CDATA follows the same content checks as ordinary text. Empty formatting elements are ignored. They reject standalone placeholders such as `TODO`, `FIXME` and `TBD`. A type using `<inheritdoc/>` must still document its primary constructor parameters. Overrides and interface methods can inherit the method contract. |
| SAG004 | Raw configuration belongs in `Hosting/Composition.cs`. Set `AgentCompositionType` to the fully qualified composition type, such as `SimpleAgent.Hosting.Composition` for the CLI or `SimpleAgent.Hosting.AgentHost` for the shared host. Keep Environment.ExpandEnvironmentVariables and options resolution (including monitors and snapshots) there, require non-nullable `IOptions<T>` in services, reject explicit null options arguments and chain `ValidateOnStart()` on each typed `AddOptions<T>()` registration. Supply Validate, ValidateDataAnnotations or a matching unkeyed generic IValidateOptions registration in the same compilation. Service lookups and logger injection follow local reassignments across control-flow branches. |
| SAG005 | Require guarded, non-optional loggers. Arguments evaluated before a guard, including other arguments of a this or base initializer, must not access the unguarded logger. Optional DI lookups for loggers fail for generic, keyed and `typeof` calls. Explicit null arguments fail for both method and constructor calls. Manual construction uses a logger from `GetRequiredService` in application code and an explicit test logger in tests. |
| SAG006, SAG008 | Keep fields and constants after methods, constructors and properties. Declare one type per file. Private fields use `_camelCase` and constants use `UPPER_SNAKE_CASE` under the naming rules. |
| SAG007 | Name behavioral numbers and characters, including values returned directly or used in patterns. Named local values such as `var timeout = TimeSpan.FromSeconds(37)` are allowed. Name offsets from the end, numeric object initializer values and AI metadata keys. Use named configuration keys with `GetValue`. String fallback values remain allowed. Tests may use literal data, but must name timeouts passed to `WaitAsync`, `CancellationTokenSource` and `CancelAfter`. Name delays passed to `Task.Delay` in production and test code. |
| SAG009 | Register and resolve services by interface. The check covers generic service types and explicit `typeof` arguments or local aliases, including `ServiceDescriptor` factories and constructors. |
| SAG010 | Wrap handwritten C# lines at the file’s `max_line_length` (120 by default), including test code, strings and comments. XML documentation outside tests retains SAG003. Generated files are excluded. |
| SAG011 | Use Async on Task, ValueTask and IAsyncEnumerable methods and local functions, including tests. Overrides, interface implementations and the program entry point retain their contract names. |
| SAG012 | Guard concrete inputs in primary constructors and before non-private constructors retain a required reference in a field or property. Guard required concrete reference parameters before direct member access in constructors and constructor initializers. Guard required constructor delegates before storing or capturing them. Direct forwarding to a required delegate parameter and a static adapter that immediately checks its argument are supported. Guard required interface dependencies in production constructors, including primary constructors. Primary initializers may reject null with a throw expression. Delegating overloads can forward the guard. Guard a public method's required reference parameters before direct member access. The rule follows branches and exception handlers to member, indexer, array and extension receivers, including local aliases and null-forgiving expressions. Framework guards and explicit null branches are recognized. Arbitrary helper bodies and deferred callbacks are outside this check. A guard on a reassigned parameter does not protect an alias of its original value. Guard before returning the argument directly or opening, creating or writing files. Guard file reads, FileInfo and DirectoryInfo mutations, directory creation, list patterns and Task.FromResult or ValueTask.FromResult returns through locals. Guard the wrapped value itself before use. |
| SAG013 | Accept IFoo when Foo implements IFoo. Generic DI service and implementation registrations also establish a contract for differently named classes in the same compilation, including tests. Referenced implementations exposing a public application interface with instance operations are checked even when registration lives in another project. Records, standard collections and forwarding overloads are exempt. |
| SAG014 | Read-only wrappers over caller-owned mutable collections stay live. Copy first and avoid returning mutable indexes from application helpers into read-only properties. Copy mutable collection or array arguments before assigning them to public or internal read-only collection properties. Internal getters and methods also require snapshots. Internal auto-properties must not expose mutable collection types. Use read-only inputs on service interfaces and immutable collections on public records. The check looks through nested collections and detects public getters returning mutable fields or sharing nested storage through shallow collection copies. It checks selector aliases, deferred LINQ and read-only wrappers over mutable fields. Materialize a snapshot before returning it. Explicit observable UI collections remain live. Arbitrary helper methods are outside this check. Binding options, copied values and test fixtures are exempt. The legacy IMcpSession.ConnectedServers contract is retained for compatibility. Use ServerTools for immutable snapshots. The rule follows both inputs of deferred unions, concatenations, joins, grouping and ordering. Array inputs are limited to params and legacy IWorkEngine start methods. Getter checks follow local assignments across branches, switch arms and ArraySegment backing arrays. Includes queues, stacks, sets, non-generic IEnumerable, Task and ValueTask results and both sides of null coalescing expressions. |
| SAG015 | Name repeated JsonElement and Utf8JsonWriter fields, literal keys in the Tools and OpenAI Required helpers and string index assignments on dictionaries passed to JSON serialization directly or through a local factory in the same file. Name dictionary keys supplied to CodexProtocol.CallAsync. Name repeated schema enum literals shared with protocol parsing in the same type. Ordinary maps and test fixtures are exempt. Use named constants for the method argument to CodexProtocol.CallAsync, including conditional, switch and fallback branches. |
| SAG016 | Reserve partial types for XAML and source-generated declarations, including GeneratedRegex. A .xaml.cs suffix alone does not qualify. IDE0161 requires file-scoped namespaces and IDE0065 puts using directives before them. |
| SAG017 | Explicit instance registrations also establish a mapping. Architecture tests inspect shared and CLI registrations in the integration assembly. Desktop consumers must also inject implementations of application interfaces with instance operations, regardless of naming pairs. SealBot view models and subscription state must also receive application adapters through their interfaces, even across assemblies. This covers matching I-prefixed application contracts and behavioral service interfaces outside domain models. Records and framework types are exempt from the desktop check. Resolve implementations registered in this compilation through DI. The configured composition type, registration callbacks and dedicated factories returning the service interface can construct them. Type-based registrations and ServiceDescriptor constructors and factories are included. Production consumers also honor the host registrations for ArchiveReader, DownloadDecoder and LocalFunctionDispatcher across project boundaries. Checks runtime service types and factory returns for lambdas and named methods, including conditional and switch branches. Architecture tests also verify both fixture assemblies against storage, skill and reader registrations. |
| SAG018 | Path-based XML writes and method groups referencing infrastructure operations belong in adapters. XML loaders accepting a path or URI belong in adapters. Parsing XML text or a supplied stream is allowed. Move filesystem, HTTP and database operations out of the Models assembly and SimpleAgent.Models namespaces. In-memory streams and path manipulation are allowed. StreamReader and StreamWriter overloads taking a path count as filesystem access. Includes ZIP operations on paths, file-backed memory maps, socket operations, TCP and UDP clients, WebSockets and DNS lookups. |
| SAG019 | Name literal string code arguments on Issue, Failure, Error, Diagnostic, Rejection and Repair types. Test inputs, messages and ordinary codes are exempt. The rule also checks Code assignments, with expressions and local aliases. Conditions are excluded. Checks field and property initializers and values selected through conditional local assignments. Interpolated strings and calls to string.Concat or string.Format belong in messages, not in stable Code fields. |
| SAG020 | Delegate XML writes by path and file method groups to adapters. Keep path-based XML loading in adapters. Parsing supplied XML text and streams is allowed. SealBot ViewModel types and SubscriptionState delegate filesystem, HTTP and database operations to adapters. Pure path operations and test projects are exempt. Covers ZIP operations on paths and file-backed memory maps. Also covers ConversationState, DashboardModel, direct socket operations, WebSockets and DNS lookups. |
| SAG021 | Pass the token directly to ReadLineAsync or ReadToEndAsync when the receiver offers a cancellable overload. WaitAsync with only a cancellation token leaves the underlying read running. Timeout waits and unrelated tasks are exempt. Checks compatible accessible overloads, omitted optional tokens, explicit default, None, parameterless CancellationToken construction, ValueTask.AsTask and single-use alias chains. A second consumer of the original read exempts the wait. |
| IDE1006 | Prefix interface names with I. The repository naming rules also check private fields and constants. |
