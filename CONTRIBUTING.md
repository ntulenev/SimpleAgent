# Contributing to SimpleAgent

Start with [the repository rules](AGENTS.md). They apply to human contributors and coding agents.
For the request path and project boundaries, see [Architecture](docs/architecture.md).

## Local checks

Use a `feature/*` branch and run these commands from the repository root. The full solution includes
SealBot, a Windows WPF application. Use Windows, the .NET 10 SDK selected by [global.json](global.json)
and PowerShell 7. The offline tests use local fixtures and require no provider credentials.

```powershell
dotnet build SimpleAgent.slnx -c Release
dotnet format whitespace SimpleAgent.slnx --no-restore --verify-no-changes
dotnet format style SimpleAgent.slnx --no-restore --diagnostics IDE0005 --severity info --verify-no-changes
# Install the browser once per Playwright version for the local web fixtures.
pwsh -NoProfile -File ./src/SimpleAgent/bin/Release/net10.0/playwright.ps1 install chromium --only-shell
dotnet test SimpleAgent.slnx -c Release --no-build
git diff --check
```

For changes to analyzers, shared build settings or coding rules, also run
`pwsh -NoProfile -File ./build/verify-rules.ps1`. The script compiles small projects and checks
that each violation produces the expected diagnostic. See the
[diagnostic reference](docs/build.md#roslyn-diagnostics) for fixes.

If your environment supports only part of the solution, run the affected tests you can and
identify any missing checks in the PR. The [Windows workflow](.github/workflows/verify.yml)
runs the full offline suite.

## Opening a pull request

Describe the behavior before and after the change. Include a reproducible example or regression test,
list the checks you ran and flag changes to saved data, configuration or public contracts.
For UI changes, include a screenshot with sensitive data removed.
