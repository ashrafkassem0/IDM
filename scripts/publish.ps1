# Publishes the desktop app, native host, and CLI for win-x64 next to the
# built browser extensions. The publish is framework-dependent and expects the
# .NET 10 desktop runtime. A self-contained publish is used only when the
# framework-dependent publish fails, or when -SelfContained is passed (the
# installer build does this so the Setup exe runs without a preinstalled runtime).
[CmdletBinding()]
param(
    [switch]$SelfContained,
    [string]$PublishDirectory,
    [string]$Version
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($PublishDirectory)) {
    $publishRoot = Join-Path $repoRoot 'artifacts\publish\win-x64'
}
elseif ([System.IO.Path]::IsPathRooted($PublishDirectory)) {
    $publishRoot = $PublishDirectory
}
else {
    $publishRoot = Join-Path $repoRoot $PublishDirectory
}
$stagingRoot = Join-Path $repoRoot 'artifacts\publish\_staging'

function Invoke-Native {
    param(
        [Parameter(Mandatory = $true)]
        [string]$FileName,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    & $FileName @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$FileName $($Arguments -join ' ') exited with code $LASTEXITCODE."
    }
}

function Test-ExcludedPublishFile {
    param([Parameter(Mandatory = $true)][string]$FileName)

    $extension = [System.IO.Path]::GetExtension($FileName)
    return (
        $FileName -eq 'Idm.db' -or
        $FileName -eq 'idm.sqlite' -or
        $FileName -eq 'secret' -or
        $extension -eq '.db' -or
        $extension -eq '.sqlite'
    )
}

function Copy-Tree {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$Destination,
        [string[]]$ExcludedDirectories = @()
    )

    $sourceFull = (Resolve-Path -LiteralPath $Source).Path.TrimEnd('\')
    Get-ChildItem -LiteralPath $sourceFull -Recurse -Force -File | ForEach-Object {
        $relative = $_.FullName.Substring($sourceFull.Length).TrimStart('\')
        $segments = $relative -split '\\'
        if ($segments.Length -gt 1) {
            $directories = $segments[0..($segments.Length - 2)]
            foreach ($directory in $directories) {
                if ($ExcludedDirectories -contains $directory) {
                    return
                }
            }
        }

        if (Test-ExcludedPublishFile -FileName $segments[-1]) {
            return
        }

        if ($segments[-1] -eq '.gitignore' -or [System.IO.Path]::GetExtension($segments[-1]) -eq '.mjs') {
            return
        }

        $target = Join-Path $Destination $relative
        $parent = Split-Path -Parent $target
        if (-not (Test-Path -LiteralPath $parent)) {
            New-Item -ItemType Directory -Path $parent -Force | Out-Null
        }

        Copy-Item -LiteralPath $_.FullName -Destination $target -Force
    }
}

function Publish-Projects {
    param([Parameter(Mandatory = $true)][bool]$SelfContained)

    if (Test-Path -LiteralPath $stagingRoot) {
        Remove-Item -LiteralPath $stagingRoot -Recurse -Force
    }

    $flag = if ($SelfContained) { 'true' } else { 'false' }
    $projects = @(
        @{ Name = 'Idm.App'; Project = Join-Path $repoRoot 'src\Idm.App\Idm.App.csproj' },
        @{ Name = 'Idm.Host'; Project = Join-Path $repoRoot 'src\Idm.Host\Idm.Host.csproj' },
        @{ Name = 'Idm.Cli'; Project = Join-Path $repoRoot 'src\Idm.Cli\Idm.Cli.csproj' },
        @{ Name = 'Idm.ChromePolicy'; Project = Join-Path $repoRoot 'src\Idm.ChromePolicy\Idm.ChromePolicy.csproj' }
    )

    $versionArgs = @()
    if (-not [string]::IsNullOrWhiteSpace($Version)) {
        $fileVersion = $Version
        if (($fileVersion.Split('.')).Count -eq 3) {
            $fileVersion = "$fileVersion.0"
        }

        $versionArgs = @(
            "-p:Version=$Version",
            "-p:FileVersion=$fileVersion",
            "-p:InformationalVersion=$Version",
            '-p:DebugType=none',
            '-p:DebugSymbols=false'
        )
    }

    foreach ($entry in $projects) {
        $output = Join-Path $stagingRoot $entry.Name
        Invoke-Native -FileName 'dotnet' -Arguments (@(
            'publish', $entry.Project,
            '-c', 'Release',
            '-f', 'net10.0-windows',
            '-r', 'win-x64',
            '--self-contained', $flag,
            '-p:UseAppHost=true',
            '-p:PublishSingleFile=false',
            '-o', $output
        ) + $versionArgs)
    }
}

if ($SelfContained) {
    $frameworkDependent = $false
    Publish-Projects -SelfContained $true
}
else {
    $frameworkDependent = $true
    try {
        Publish-Projects -SelfContained $false
    }
    catch {
        $frameworkDependent = $false
        Write-Warning "Framework-dependent win-x64 publish failed ($($_.Exception.Message)). Retrying as a self-contained publish."
        Publish-Projects -SelfContained $true
    }
}

$chromiumRoot = Join-Path $repoRoot 'extensions\chromium'
$typescript = Join-Path $chromiumRoot 'node_modules\typescript\lib\tsc.js'
Push-Location -LiteralPath $chromiumRoot
try {
    if (-not (Test-Path -LiteralPath $typescript)) {
        Invoke-Native -FileName 'npm' -Arguments @('install')
    }

    Invoke-Native -FileName 'npm' -Arguments @('run', 'build')
}
finally {
    Pop-Location
}

if (Test-Path -LiteralPath $publishRoot) {
    Remove-Item -LiteralPath $publishRoot -Recurse -Force
}

New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null

# The desktop app is copied last. Host and CLI target net10.0-windows without
# WPF, so their publish output contains a small WindowsBase reference assembly.
# Copying that after the app would replace the real WindowsBase and the UI
# would fail to start.
foreach ($name in @('Idm.Host', 'Idm.Cli', 'Idm.ChromePolicy', 'Idm.App')) {
    Copy-Tree -Source (Join-Path $stagingRoot $name) -Destination $publishRoot
}

$extensionExclusions = @('node_modules', 'test', 'tests')
Copy-Tree -Source (Join-Path $repoRoot 'extensions\chromium') -Destination (Join-Path $publishRoot 'chromium') -ExcludedDirectories $extensionExclusions
Copy-Tree -Source (Join-Path $repoRoot 'extensions\firefox') -Destination (Join-Path $publishRoot 'firefox') -ExcludedDirectories $extensionExclusions

Get-ChildItem -LiteralPath $publishRoot -Recurse -Force -File |
    Where-Object { Test-ExcludedPublishFile -FileName $_.Name } |
    Remove-Item -Force

Remove-Item -LiteralPath $stagingRoot -Recurse -Force

$appExe = Join-Path $publishRoot 'Idm.App.exe'
$hostExe = Join-Path $publishRoot 'Idm.Host.exe'
$cliExe = Join-Path $publishRoot 'Idm.Cli.exe'
$policyExe = Join-Path $publishRoot 'Idm.ChromePolicy.exe'
if (-not (Test-Path -LiteralPath $appExe) -or
    -not (Test-Path -LiteralPath $hostExe) -or
    -not (Test-Path -LiteralPath $cliExe) -or
    -not (Test-Path -LiteralPath $policyExe)) {
    throw "Publish folder is missing Idm.App.exe, Idm.Host.exe, Idm.Cli.exe, or Idm.ChromePolicy.exe."
}

foreach ($extension in @('chromium', 'firefox')) {
    $manifest = Join-Path $publishRoot (Join-Path $extension 'manifest.json')
    if (-not (Test-Path -LiteralPath $manifest)) {
        throw "Publish folder is missing $extension\manifest.json."
    }
}

$forbidden = @(Get-ChildItem -LiteralPath $publishRoot -Recurse -Force -File |
    Where-Object { $_.Name -eq 'Idm.db' -or $_.Name -eq 'secret' })
if ($forbidden.Count -gt 0) {
    throw "Publish folder contains user data or a secret file."
}

$mode = if ($frameworkDependent) { 'framework-dependent' } else { 'self-contained' }
Write-Host "Published $mode win-x64 to $publishRoot"
