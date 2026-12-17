# Run after the Release solution build. Each invocation verifies a fresh publish directory.
#Requires -Version 7.0
param([switch]$KeepOutput, [switch]$Package)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'BuildArtifacts.psm1') -Force
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$version = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
if ($Package -and (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64')) {
    throw 'Build the Windows archives with x64 PowerShell and the x64 .NET SDK on Windows.'
}
$relative = "obj/publish-checks/$([Guid]::NewGuid().ToString('N'))"
$output = Get-ArtifactPath $relative
$cli = Join-Path $output 'cli/SimpleAgent.dll'
$oldKey = $env:OPENAI_API_KEY
$oldNative = $PSNativeCommandUseErrorActionPreference
[void](New-Item -ItemType Directory -Path $output)
try {
    $PSNativeCommandUseErrorActionPreference = $true
    foreach ($target in @('SimpleAgent', 'SealBot')) {
        $folder = if ($target -eq 'SimpleAgent') { 'cli' } else { 'desktop' }
        $destination = Join-Path $output $folder
        dotnet publish (Join-Path $root "src/$target") -c Release --no-build -o $destination
        $assembly = Join-Path $destination "$target.dll"
        $product = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly).ProductVersion
        if ($product.Split('+')[0] -cne $version) {
            throw "$target is $product. Rebuild the solution for $version."
        }
        if ($Package -and !(Test-Path -LiteralPath (Join-Path $destination "$target.exe") -PathType Leaf)) {
            throw "Missing $target Windows executable."
        }
        foreach ($asset in @("$target.dll", 'tessdata/eng.traineddata', '.playwright/package/package.json',
            'SimpleAgent.Presentation.dll', 'SimpleAgent.Tools.dll', 'SimpleAgent.Documents.dll',
            'SimpleAgent.Web.dll', 'SimpleAgent.Mcp.dll', 'SimpleAgent.Hosting.dll', 'SimpleAgent.Logic.dll',
            'SimpleAgent.Skills.dll',
            'Microsoft.Agents.AI.Harness.dll', 'Microsoft.Agents.AI.dll', 'Microsoft.Extensions.AI.dll')) {
            if (!(Test-Path -LiteralPath (Join-Path $destination $asset) -PathType Leaf)) {
                throw "Missing $target asset $asset"
            }
        }
    }

    if (Test-Path -LiteralPath (Join-Path $output 'desktop/SimpleAgent.dll')) {
        throw 'SealBot unexpectedly includes the CLI executable.'
    }

    $env:OPENAI_API_KEY = $null
    $demo = dotnet $cli demo --plain
    if (($demo -join ' ').Contains([char]27)) { throw 'Plain mode emitted an ANSI escape sequence.' }
    if (($demo -join ' ') -notmatch '2 model turns') { throw 'Demo did not complete both turns.' }
    dotnet $cli replay (Join-Path $root 'examples/ecb-trip/run.jsonl') --plain | Out-Null
    $PSNativeCommandUseErrorActionPreference = $false
    dotnet $cli ask 'setup check' --no-web --plain 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 2) { throw 'A missing API key must fail at setup.' }

    # The missing attachment exercises Python input, reporting and batch recovery before any HTTP request.
    $PSNativeCommandUseErrorActionPreference = $true
    $env:OPENAI_API_KEY = 'offline-fixture'
    $dataset = Join-Path $output 'metadata.jsonl'
    $report = Join-Path $output 'report.jsonl'
    $submission = Join-Path $output 'submission.jsonl'
    Set-Content -LiteralPath $dataset -Value '{"task_id":"offline","Question":"Read","file_name":"missing.txt"}'
    dotnet $cli eval gaia --dataset $dataset --output $submission --report $report --no-web --plain
    $result = Get-Content -LiteralPath $report | ConvertFrom-Json
    if ($result.status -ne 'failed' -or $result.started_turns -ne 0 -or $result.task_id -ne 'offline') {
        throw 'Unexpected offline evaluation result.'
    }
    if ($Package) {
        # Keep test reports and the temporary dataset outside the two archives.
        $packages = Join-Path (Get-ArtifactPath 'obj') "packages-$version-$([Guid]::NewGuid().ToString('N'))"
        [void](New-Item -ItemType Directory -Path $packages)
        $targets = [ordered]@{ SimpleAgent = 'cli'; SealBot = 'desktop' }
        $checksums = foreach ($target in $targets.Keys) {
            $name = "$target-$version-win-x64.zip"
            $archive = Join-Path $packages $name
            $source = Join-Path $output $targets[$target]
            # ZipFile includes the hidden Playwright browser driver directory.
            [IO.Compression.ZipFile]::CreateFromDirectory($source, $archive)
            $zip = [IO.Compression.ZipFile]::OpenRead($archive)
            try {
                foreach ($entry in @("$target.exe", "$target.dll", '.playwright/package/package.json')) {
                    if (!$zip.GetEntry($entry)) { throw "Missing $entry in $name." }
                }
            }
            finally { $zip.Dispose() }
            "$((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant())  $name"
        }
        Set-Content -LiteralPath (Join-Path $packages 'SHA256SUMS.txt') -Value $checksums -Encoding utf8NoBOM
        Write-Output "Archives in $packages"
    }
    Write-Output "Verified both published outputs in $output"
}
finally {
    $env:OPENAI_API_KEY = $oldKey
    $PSNativeCommandUseErrorActionPreference = $oldNative
    if (!$KeepOutput) { Remove-TemporaryBuild $relative }
}
