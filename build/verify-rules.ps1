# Build temporary consumers under the repository so the real MSBuild imports apply.
param([string]$MSBuildPath)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$parent = [IO.Path]::GetFullPath((Join-Path $root 'obj/rule-checks'))
$probe = Join-Path $parent ([Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Force -Path $probe)

function Invoke-Probe([bool]$testProject, [string[]]$expected, [hashtable]$Counts = @{}, [string]$CompositionType) {
    $project = Join-Path $probe 'Probe.csproj'
    $properties = @("-p:ProbeIsTest=$testProject")
    if ($CompositionType) { $properties += "-p:ProbeCompositionType=$CompositionType" }
    if ($MSBuildPath) {
        $output = & $MSBuildPath $project -restore -nologo -p:Configuration=Release @properties 2>&1
    } else {
        $output = & dotnet build $project -c Release --nologo @properties 2>&1
    }
    $code = $LASTEXITCODE
    $log = $output -join [Environment]::NewLine
    if ($log -match '\bAD0001\b') { throw "Analyzer crashed.$([Environment]::NewLine)$log" }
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

    # MSBuild repeats errors in the summary. Count distinct source locations in the single probe file.
    foreach ($id in $Counts.Keys) {
        $pattern = "\((\d+,\d+)(?:,\d+,\d+)?\)[^\r\n]*?\b$id\b"
        $locations = [regex]::Matches($log, $pattern) | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
        if (@($locations).Count -ne $Counts[$id]) {
            throw "Expected $($Counts[$id]) occurrences of $id.$([Environment]::NewLine)$log"
        }
    }
}

try {
    Set-Content -LiteralPath (Join-Path $probe 'Probe.csproj') -Value @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <IsTestProject>$(ProbeIsTest)</IsTestProject>
    <AgentCompositionType>$(ProbeCompositionType)</AgentCompositionType>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.Hosting" />
    <PackageReference Include="Microsoft.Extensions.AI.Abstractions" />
  </ItemGroup>
</Project>
'@
    $source = Join-Path $probe 'Probe.cs'
    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>Exercises the configuration, metadata and layout boundaries.</summary>
internal sealed class Limits
{
    internal Limits(IOptions<Limits>? settings = null) { }
    internal static void Register(IServiceCollection services) => services.AddOptions<Limits>().Validate(o => true);
    internal static Limits Read(IServiceProvider services) => services.GetRequiredService<IOptions<Limits>>().Value;
    internal static object ReadTyped(IServiceProvider services) =>
        services.GetRequiredService(typeof(IOptions<Limits>));
    internal static object? ReadOptional(IServiceProvider services) => services.GetService(typeof(IOptions<Limits>));
    internal static Limits Create() => new() { Size = 24 };
    internal static string Compare(string[] steps) => steps[^2];
    internal static AdditionalPropertiesDictionary Data() => new() { ["thread"] = true };
    internal static bool Contains(AdditionalPropertiesDictionary data) => data.TryGetValue("thread", out _);
    private const int DEFAULT_SIZE = 24;
    internal int Size { get; set; }
}
'@
    Invoke-Probe $false @('SAG004', 'SAG006', 'SAG007') -Counts @{ SAG004 = 5; SAG006 = 1; SAG007 = 4 }
    Invoke-Probe $true @('SAG006')

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>Names protocol keys and supplies validated options explicitly.</summary>
internal sealed class Limits
{
    internal static void Register(IServiceCollection services) =>
        services.AddOptions<Limits>().Validate(o => o.Size > 0).ValidateOnStart();

    internal static Limits Read(IOptions<Limits> options) => options.Value;
    internal static Limits Create() => new() { Size = DEFAULT_SIZE };
    internal static string Compare(string[] steps) => steps[^PAIR];
    internal static AdditionalPropertiesDictionary Data() => new() { [THREAD] = true };
    internal static bool Contains(AdditionalPropertiesDictionary data) => data.TryGetValue(THREAD, out _);
    internal int Size { get; set; }

    private const int DEFAULT_SIZE = 24;
    private const int PAIR = 2;
    private const string THREAD = "thread";
}
'@
    Invoke-Probe $false @()
    Invoke-Probe $true @()

    Set-Content -LiteralPath $source -Value @'
internal static class Waits
{
    internal static Task Finish(Task work) => work.WaitAsync(TimeSpan.FromSeconds(10));
    internal static CancellationTokenSource Create() => new(TimeSpan.FromSeconds(5));
    internal static void Schedule(CancellationTokenSource source) => source.CancelAfter(5000);
}
'@
    Invoke-Probe $true @('SAG007') -Counts @{ SAG007 = 3 }
    Set-Content -LiteralPath $source -Value @'
internal static class Waits
{
    internal static Task Finish(Task work) => work.WaitAsync(_timeout);
    internal static CancellationTokenSource Create() => new(_timeout);
    internal static void Schedule(CancellationTokenSource source) => source.CancelAfter(_timeout);
    internal static bool Check(TimeSpan actual) => actual == TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);
}
'@
    Invoke-Probe $true @()

    Set-Content -LiteralPath $source -Value @'
internal sealed class Undocumented
{
    private sealed class Nested { }
    public void Execute() { }
}
'@
    Invoke-Probe $false @("SAG001", "'Undocumented'", "'Nested'", "'Execute'", 'SAG008')
    Invoke-Probe $true @('SAG008')
    Set-Content -LiteralPath $source -Value 'internal sealed class Undocumented { public void Execute() { } }'
    Invoke-Probe $false @('SAG001')
    Invoke-Probe $true @()

    Set-Content -LiteralPath $source -Value @'
namespace First { public interface IReader { } }
namespace Second { public interface IWriter { } }
internal delegate void Callback();
internal enum Choice { Yes, No }
internal readonly record struct Key(int Value);
'@
    Invoke-Probe $false @("SAG008", "Move 'IWriter'", "Move 'Callback'", "Move 'Choice'", "Move 'Key'")
    Invoke-Probe $true @('SAG008')
    Set-Content -LiteralPath $source -Value 'internal partial class Example { }'
    Set-Content -LiteralPath (Join-Path $probe 'Example.Part.cs') -Value @'
/// <summary>Another part of a single type.</summary>
internal partial class Example { }
'@
    Set-Content -LiteralPath (Join-Path $probe 'Generated.g.cs') -Value @'
// <auto-generated/>
internal class GeneratedA { }
internal class GeneratedB { }
'@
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

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.DependencyInjection;

/// <summary>Exercises configuration and limits inside expressions.</summary>
internal sealed class Limits
{
    internal bool Accept(int size)
    {
        var fits = size < 4096;
        return fits;
    }

    internal void Register(IServiceCollection services) =>
        services.AddOptions<Limits>().BindConfiguration(SECTION);

    /// <inheritdoc cref="object.ToString"/>
    public void Unrelated() { }

    private const string SECTION = "Limits";
}
'@
    Invoke-Probe $false @('SAG001', 'SAG004', 'SAG007')

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.Logging;

internal sealed class TestWorker
{
    private readonly ILogger _log;

    internal TestWorker(ILogger logger)
    {
        _log = logger;
        ArgumentNullException.ThrowIfNull(logger);
    }
}
'@
    Invoke-Probe $true @('SAG005', 'SAG006')

    Set-Content -LiteralPath $source -Value @'
/// <summary>Checks a limit.</summary>
internal sealed class Budget
{
    internal bool Allows(int count) => count is <= 123;
}
'@
    Invoke-Probe $false @('SAG007')

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.DependencyInjection;

/// <summary>Checks an inline section name even when binding through an extension method.</summary>
internal sealed class Binding
{
    internal void Register(IServiceCollection services) =>
        services.AddOptions<Binding>().BindConfiguration("Binding");
}
'@
    Invoke-Probe $false @('SAG004', 'SAG007')

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.DependencyInjection;

/// <summary>Exercises registrations and resolutions with and without keys.</summary>
internal sealed class Services
{
    internal void Register(IServiceCollection services, IServiceProvider provider)
    {
        services.AddScoped<Services>();
        _ = provider.GetRequiredService<MemoryStream>();
        _ = provider.GetRequiredKeyedService<StringReader>("read");
        _ = provider.GetService(typeof(StreamReader));
    }
}
'@
    Invoke-Probe $false @('SAG009', "instead of 'Services'", "instead of 'MemoryStream'", "instead of 'StringReader'",
        "instead of 'StreamReader'")
    Invoke-Probe $true @('SAG009')
    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.DependencyInjection;

/// <summary>Registers a concrete implementation behind an interface.</summary>
internal sealed class Services
{
    internal void Register(IServiceCollection services, IServiceProvider provider)
    {
        services.AddScoped<IDisposable, MemoryStream>();
        _ = provider.GetRequiredService<IDisposable>();
    }
}
'@
    Invoke-Probe $false @()

    # Inheriting a type summary does not document new primary constructor parameters.
    Set-Content -LiteralPath $source -Value @'
/// <inheritdoc/>
internal sealed class SessionKey(string value) : IDisposable, IProgress<string>
{
    /// <inheritdoc/>
    public void Dispose() { }

    /// <inheritdoc/>
    public void Report(string message) => Console.WriteLine(message);

    internal string Value { get; } = value;
}
'@
    $key = Get-Content -LiteralPath $source -Raw
    Invoke-Probe $false @('SAG002', "'value'")
    Invoke-Probe $true @()
    $documented = $key.Replace('internal sealed', "/// <param name=`"value`">The session identifier.</param>`ninternal sealed")
    Set-Content -LiteralPath $source -Value $documented
    Invoke-Probe $false @()
    Set-Content -LiteralPath $source -Value ($documented.Replace('The session identifier.', 'TBD'))
    Invoke-Probe $false @('SAG002', "'value'")

    Set-Content -LiteralPath $source -Value @'
/// <summary>TODO</summary>
internal static class Pending
{
    /// <summary>
    /// fixme.
    /// </summary>
    public static void Execute() { }
}
'@
    Invoke-Probe $false @('SAG001', "'Pending'", "'Execute'")
    Invoke-Probe $true @()
    Set-Content -LiteralPath $source -Value @'
/// <summary>Collects TODO items from source files.</summary>
internal static class Notes
{
    /// <summary>Returns the note length.</summary>
    /// <param name="text">The note content.</param>
    public static int Length(string text) => text.Length;
}
'@
    Invoke-Probe $false @()

    # Each expression must produce a separate diagnostic, including both alternatives in the pattern.
    Set-Content -LiteralPath $source -Value @'
/// <summary>Checks retry decisions.</summary>
internal static class RetryPolicy
{
    internal static int RetryCount() => 17;
    internal static int Offset() { return (-42); }
    internal static bool IsBusy(int code) => code is 429 or 503;
    internal static int Delay(int code) => code switch { 408 => 30, _ => 0 };
}
'@
    Invoke-Probe $false @('SAG007') -Counts @{ SAG007 = 6 }
    Invoke-Probe $true @()
    Set-Content -LiteralPath $source -Value @'
using System.Net;

/// <summary>Uses named policy values and HTTP status codes.</summary>
internal static class RetryPolicy
{
    internal static int RetryCount() => RETRIES;
    internal static bool IsBusy(HttpStatusCode code) =>
        code is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable;

    internal static TimeSpan Duration()
    {
        var timeout = TimeSpan.FromSeconds(37);
        return timeout;
    }

    private const int RETRIES = 17;
}
'@
    Invoke-Probe $false @()

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.Logging;

/// <summary>Forwards the caller's logger.</summary>
internal sealed class Worker
{
    internal static void Run(ILogger<Worker> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        Write(null!);
        Write(log: default!);
        WriteTyped((ILogger<Worker>)null!);
    }

    private static void Write(ILogger log) => ArgumentNullException.ThrowIfNull(log);
    private static void WriteTyped(ILogger<Worker> log) => ArgumentNullException.ThrowIfNull(log);
}
'@
    $forward = Get-Content -LiteralPath $source -Raw
    Invoke-Probe $false @('SAG005') -Counts @{ SAG005 = 3 }
    Invoke-Probe $true @('SAG005') -Counts @{ SAG005 = 3 }
    $forward = $forward.Replace('(ILogger<Worker>)null!', 'logger').Replace('null!', 'logger').Replace('default!', 'logger')
    Set-Content -LiteralPath $source -Value $forward
    Invoke-Probe $false @()
    Invoke-Probe $true @()

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>Requires a configured logger for manual construction.</summary>
internal sealed class Worker
{
    internal Worker(ILogger<Worker> log) => ArgumentNullException.ThrowIfNull(log);

    internal static Worker Create(IServiceProvider services) =>
        new Worker(services.GetRequiredService<ILogger<Worker>>());
}
'@
    Invoke-Probe $false @()
    $construction = Get-Content -LiteralPath $source -Raw
    Set-Content -LiteralPath $source -Value ($construction.Replace('services.GetRequiredService<ILogger<Worker>>()', 'null!'))
    Invoke-Probe $false @('SAG005')
    Invoke-Probe $true @('SAG005')

    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.DependencyInjection;

/// <summary>Registers services by descriptor.</summary>
internal static class Descriptors
{
    internal static void Register(IServiceCollection services)
    {
        services.Add(ServiceDescriptor.Singleton<MemoryStream, MemoryStream>());
        services.Add(ServiceDescriptor.KeyedScoped<StringReader, StringReader>("read"));
        services.Add(ServiceDescriptor.Describe(typeof(StreamReader), typeof(StreamReader), ServiceLifetime.Scoped));
        services.Add(new ServiceDescriptor(typeof(StringWriter), typeof(StringWriter), ServiceLifetime.Transient));
    }
}
'@
    Invoke-Probe $false @('SAG009', "instead of 'MemoryStream'", "instead of 'StringReader'",
        "instead of 'StreamReader'", "instead of 'StringWriter'") -Counts @{ SAG009 = 4 }
    Invoke-Probe $true @('SAG009') -Counts @{ SAG009 = 4 }
    Set-Content -LiteralPath $source -Value @'
using Microsoft.Extensions.DependencyInjection;

/// <summary>Uses descriptors with interface service types.</summary>
internal static class Descriptors
{
    internal static void Register(IServiceCollection services)
    {
        services.Add(ServiceDescriptor.Singleton<IDisposable, MemoryStream>());
        services.Add(ServiceDescriptor.KeyedScoped<IDisposable, MemoryStream>("read"));
        services.Add(ServiceDescriptor.Describe(typeof(IDisposable), typeof(MemoryStream), ServiceLifetime.Scoped));
        services.Add(new ServiceDescriptor(typeof(IDisposable), typeof(MemoryStream), ServiceLifetime.Transient));
    }
}
'@
    Invoke-Probe $false @()
    Invoke-Probe $true @()

    # Both the project declaration and the exact source file are required for raw configuration.
    $composition = @'
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Probe.Hosting;

/// <summary>Reads a named host setting.</summary>
internal static class Composition
{
    internal static string? Read(IConfiguration raw, string key) => raw[key];
    internal static object ReadTyped(IServiceProvider services) =>
        services.GetRequiredService(typeof(IOptions<object>));
    internal static object ReadGeneric(IServiceProvider services) => services.GetRequiredService<IOptions<object>>();
}
'@
    Set-Content -LiteralPath $source -Value $composition
    Invoke-Probe $false @('SAG004') -CompositionType 'Probe.Hosting.Composition'
    Set-Content -LiteralPath $source -Value ''
    $hosting = New-Item -ItemType Directory -Path (Join-Path $probe 'Hosting')
    $compositionFile = Join-Path $hosting.FullName 'Composition.cs'
    Set-Content -LiteralPath $compositionFile -Value $composition
    Invoke-Probe $false @('SAG004')
    Invoke-Probe $false @('SAG004') -CompositionType 'Probe.Hosting.Unrelated'
    Invoke-Probe $false @() -CompositionType 'Probe.Hosting.Composition'
    Set-Content -LiteralPath $compositionFile -Value ''

    # End on a positive control so callers also receive a successful native exit code.
    Set-Content -LiteralPath $source -Value @'
/// <summary>Checks an inherited contract and a named comparison limit.</summary>
internal sealed class Limits
{
    /// <inheritdoc />
    public override string ToString() => nameof(Limits);

    internal bool Accept(int size)
    {
        var fits = size < MAX_SIZE;
        return fits;
    }

    private const int MAX_SIZE = 4096;
}
'@
    Invoke-Probe $false @()
}
finally {
    $resolved = (Resolve-Path -LiteralPath $probe).Path
    if ([IO.Path]::GetDirectoryName($resolved) -ne $parent) { throw 'Unexpected probe directory.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
