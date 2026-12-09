# Build temporary consumers under the repository so the real MSBuild imports apply.
param([string]$MSBuildPath)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$parent = [IO.Path]::GetFullPath((Join-Path $root 'obj/rule-checks'))
$probe = Join-Path $parent ([Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Force -Path $probe)

function Invoke-Probe([bool]$testProject, [string[]]$expected) {
    $project = Join-Path $probe 'Probe.csproj'
    if ($MSBuildPath) {
        $output = & $MSBuildPath $project -restore -nologo -p:Configuration=Release "-p:ProbeIsTest=$testProject" 2>&1
    } else {
        $output = & dotnet build $project -c Release --nologo "-p:ProbeIsTest=$testProject" 2>&1
    }
    $code = $LASTEXITCODE
    $log = $output -join [Environment]::NewLine
    if ($expected.Length -eq 0) {
        if ($code -ne 0) { throw "Expected a successful build.$([Environment]::NewLine)$log" }
        Write-Output 'PASS  Probe compiled without errors.'
        return
    }

    if ($code -eq 0) { throw 'Expected analyzer errors, but the build succeeded.' }
    foreach ($diagnostic in $expected) {
        if ($log -notmatch [regex]::Escape($diagnostic)) { throw "Missing $diagnostic in build output.$([Environment]::NewLine)$log" }
        Write-Output "PASS  Compiler reported $diagnostic"
    }
}

try {
    Set-Content -LiteralPath (Join-Path $probe 'Probe.csproj') -Value @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><IsTestProject>$(ProbeIsTest)</IsTestProject></PropertyGroup>
  <ItemGroup><PackageReference Include="Microsoft.Extensions.Hosting" /></ItemGroup>
</Project>
'@
    $source = Join-Path $probe 'Probe.cs'
    Set-Content -LiteralPath $source -Value @'
internal sealed class Undocumented
{
    private sealed class Nested { }
    public void Execute() { }
}
'@
    Invoke-Probe $false @("SAG001", "'Undocumented'", "'Nested'", "'Execute'")
    Invoke-Probe $true @()

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Exercises the shared compile-time rules.</summary>
internal sealed class Probe
{
    private const int One = 1;

    /// <summary>Combines the supplied values.</summary>
    public int BadDocs(int number) => number + 42;

    /// <summary>Reads environment-specific data.</summary>
    public string? Read(IConfiguration raw) => raw["key"];

    /// <summary>Starts logging.</summary>
    public void Start(ILogger? logger = null) => (logger ?? NullLogger.Instance).LogInformation("Started");

    /// <summary>Misplaced opening tag.
    /// </summary>
    public void Layout() { }
}
'@
    Invoke-Probe $false @('SAG002', 'SAG003', 'SAG004', 'SAG005', 'SAG006', 'SAG007')

    Set-Content -LiteralPath $source -Value @'
/// <summary>Exercises field naming.</summary>
internal sealed class FieldNames
{
    internal int Value => WrongName + OK_CONSTANT;
    private static readonly int WrongName = 1;
    private const int OK_CONSTANT = 1;
}
'@
    Invoke-Probe $false @('IDE1006')
    $names = Get-Content -LiteralPath $source -Raw
    Set-Content -LiteralPath $source -Value ($names.Replace('WrongName', '_value').Replace('OK_CONSTANT', 'WrongConstant'))
    Invoke-Probe $false @('IDE1006')

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.Logging;

/// <summary>Checks forwarding a logger to another constructor.</summary>
internal sealed class Worker
{
    internal Worker(ILogger logger) : this(logger, true) { }
    private Worker(ILogger dependency, bool enabled) => ArgumentNullException.ThrowIfNull(dependency);
}
'@
    $guarded = Get-Content -LiteralPath $source -Raw
    Invoke-Probe $false @()
    Set-Content -LiteralPath $source -Value ($guarded.Replace('ILogger dependency', 'object dependency').Replace(
        '=> ArgumentNullException.ThrowIfNull(dependency);', '{ }'))
    Invoke-Probe $false @('SAG005')
}
finally {
    $resolved = (Resolve-Path -LiteralPath $probe).Path
    if ([IO.Path]::GetDirectoryName($resolved) -ne $parent) { throw 'Unexpected probe directory.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
