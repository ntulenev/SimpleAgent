# Working on SimpleAgent

These instructions apply to the entire repository, including tests and build tools. Contributors and
coding agents follow the same rules. Everything needed to apply them is in this checkout.

## Before editing

- Trace the affected user action from the CLI or SealBot to the relevant service and its tests.
  Read the nearest comparable implementation and the [architecture guide](docs/architecture.md).
- Check [.editorconfig](.editorconfig), [Directory.Build.props](Directory.Build.props) and
  [Directory.Build.targets](Directory.Build.targets). Keep package versions in
  [Directory.Packages.props](Directory.Packages.props). Reference packages without versions in project files.
- Keep the change focused. Preserve existing CLI syntax, configuration keys, value formats, defaults
  and persisted data unless the task calls for a change. Document any migration and test old inputs.

## Where code belongs

- Group related entities, value objects and rules by domain responsibility in `SimpleAgent.Models`.
  Preserve namespaces and public contracts when moving files. Models have no project dependencies.
- Keep direct filesystem, HTTP and database access out of SealBot view models and SubscriptionState.
  Inject an adapter for persistence and network calls. Pure path calculations can stay in the view model.
- Pass cancellation directly to ReadLineAsync or ReadToEndAsync when supported. Cancelling only
  the wait can leave a pending read that consumes the next message.
- Access files, HTTP transports and database connections through adapters outside domain models.
- Parse external input at the boundary. Use immutable value objects for constrained values and distinct
  ID types when mixing identifiers would be a bug. Carry those types through service and storage contracts.
  Guard required reference arguments with `ArgumentNullException.ThrowIfNull` at entry points.
- Put shared interfaces in `SimpleAgent.Abstractions`. Keep orchestration in `SimpleAgent.Logic`.
  Keep contracts that expose Agent Framework or Microsoft.Extensions.AI types with their orchestration
  in Logic. The current exceptions are `IAgentSessionStore`, `ISkillLoader` and `IReviewFormat`.
  Prefer framework-independent signatures for new shared contracts. Do not add SDK dependencies to
  Abstractions to move a contract.
  These projects depend only on the layers allowed by
  [ProjectBoundaryTests](tests/SimpleAgent.Tests/Architecture/ProjectBoundaryTests.cs).
- Keep HTTP, JSON, SQL and provider-specific details in adapters. Dispatchers select a handler and
  decide fallback order. Each handler recognizes and validates its own format. Distinguish an unsupported
  format from malformed input in a recognized format.
- Keep CLI and WPF behavior in their respective applications. Put shared host setup in `SimpleAgent.Hosting`.
  SealBot reaches the agent through the shared host. See the [project map](docs/build.md).
- Give consumers the narrowest collection contract they need. Use immutable snapshots for saved state
  and expose domain operations for permitted mutations. A read-only view can still reflect outside changes.

## Dependencies and configuration

- Inject service interfaces through explicit constructors, even for one implementation. Register and
  resolve services by interface, including in factories and tests. For example, use
  `services.AddScoped<IReader, Reader>()`. Models, requests and results are values.
- Construct registered implementations only at composition, in DI registration callbacks or
  in dedicated factories returning their service interface. Inject the interface elsewhere.
- Read environment variables, access `IConfiguration`, select sections and bind options in the host's
  `Hosting/Composition.cs`. Set `AgentCompositionType` to the fully qualified composition type.
  Define section names and keys once. Chain validation and `ValidateOnStart()` on each `AddOptions<T>()`.
- Require `IOptions<T>` in services. Keep option models and application code independent of raw configuration.
  Pass typed values to domain code. Preserve the existing lifetime of shared clients and per-run state.
- Require `ILogger` or `ILogger<T>`. Call `ArgumentNullException.ThrowIfNull(logger)` before storing it,
  using it or starting work. When constructors delegate, guard the logger in the receiving constructor.
  For manual construction, obtain the configured logger with `GetRequiredService`. Pass an explicit test
  logger in tests. Never use optional or nullable loggers, `NullLogger`, `NullLogger<T>` or `NullLoggerFactory`.

## C# and XML documentation

- Use UTF-8, LF, four spaces, Allman braces and file-scoped namespaces with usings above them.
  Keep C# lines within `max_line_length` (120 here), including comments, strings and test fixtures.
- Declare one type per handwritten file. Move nested types, delegates and test helpers to their own files.
  Extract a separate type when responsibilities diverge. Reserve `partial` for technical needs such as
  generated code. Prefer `internal` for host infrastructure and `sealed` for standalone implementations.
- Prefix interfaces with `I`, suffix asynchronous operations with `Async`, use `_camelCase` for private
  fields and `UPPER_SNAKE_CASE` for constant fields. Put constructors, methods and properties before
  constants and fields, including in tests. Preserve field initialization order.
- Name behavioral numbers, characters, protocol keys and other non-obvious literals by purpose.
  Reuse API constants, derive related values, use `const` for fixed values and `readonly` for runtime
  values. A local name is enough for a method-specific value. Test inputs and expected results may
  stay literal. Name delays and wait or cancellation deadlines in tests.
- Centralize stable diagnostic codes and preserve their serialized values across releases.
- Outside test projects, write meaningful English XML summaries for every handwritten type at every
  visibility and all public methods and constructors, including those on internal types. Document
  the rest of the externally visible API as required by the compiler.
- Give every parameter of a documented type, constructor or method one nonempty `<param>` using its
  exact name. Use `<inheritdoc/>` for inherited contracts. Document primary constructor parameters
  even if the type inherits its description. Align `///` with the declaration and place opening and
  closing tags of multiline elements on separate lines.

## Verification and review

- Exercise a success and a meaningful failure through the affected entry point. Test orchestration
  with typed doubles and adapters with realistic messages, including malformed ones. Use offline
  fixtures. Keep credentials, account data and live provider calls out of tests and PR artifacts.
- For task changes, check owner and model identity, saved permissions, cumulative budgets and
  restart behavior. A resumed task must respect both saved and current restrictions.
- Run the [contributor checks](CONTRIBUTING.md#local-checks) from the repository root. Report what
  passed and what you could not run. Update examples and documentation when behavior changes.
- Fix diagnostics at their source. When changing a Roslyn rule, add passing and failing examples to
  [verify-rules.ps1](build/verify-rules.ps1) and update the [diagnostic reference](docs/build.md#roslyn-diagnostics).
  Keep checks centralized and cover ordinary and test projects. Exclude generated code.
  Mark test projects with `IsTestProject=true`. Keep XML documentation enabled centrally for production
  and apply the test exemption in `Directory.Build.targets` after the project properties are available.
