# Builds one Setup exe. Double-clicking it installs Internet Download Manager
# for the current user (or for all users, if chosen in the wizard), adds a
# Start menu shortcut, and registers uninstall plus the browser native host.
[CmdletBinding()]
param(
    [string]$Version = '1.0.0'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$ProgressPreference = 'SilentlyContinue'
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$payload = Join-Path $repoRoot 'artifacts\installer\payload'
$compilerVersion = '6.7.3'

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

function Test-ForbiddenFile {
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

function Get-InnoCompiler {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            return $candidate
        }
    }

    $toolsRoot = Join-Path $repoRoot 'artifacts\tools\innosetup'
    $existing = Get-ChildItem -LiteralPath $toolsRoot -Filter 'ISCC.exe' -Recurse -File -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($existing) {
        return $existing.FullName
    }

    New-Item -ItemType Directory -Path $toolsRoot -Force | Out-Null
    $nupkg = Join-Path $toolsRoot "Tools.InnoSetup.$compilerVersion.nupkg"
    $address = "https://api.nuget.org/v3-flatcontainer/tools.innosetup/$compilerVersion/tools.innosetup.$compilerVersion.nupkg"
    Write-Host "Downloading Inno Setup $compilerVersion"
    Invoke-WebRequest -Uri $address -OutFile $nupkg
    $extract = Join-Path $toolsRoot 'pkg'
    if (Test-Path -LiteralPath $extract) {
        Remove-Item -LiteralPath $extract -Recurse -Force
    }

    $zip = Join-Path $toolsRoot "Tools.InnoSetup.$compilerVersion.zip"
    Copy-Item -LiteralPath $nupkg -Destination $zip -Force
    Expand-Archive -LiteralPath $zip -DestinationPath $extract -Force
    $compiler = Get-ChildItem -LiteralPath $extract -Filter 'ISCC.exe' -Recurse -File | Select-Object -First 1
    if (-not $compiler) {
        throw "Inno Setup compiler was not found inside Tools.InnoSetup $compilerVersion."
    }

    return $compiler.FullName
}

Write-Host "Publishing self-contained win-x64"
& (Join-Path $PSScriptRoot 'publish.ps1') -SelfContained -PublishDirectory $payload -Version $Version
if (-not $?) {
    throw "publish.ps1 failed."
}

Get-ChildItem -LiteralPath $payload -Recurse -Force -File |
    Where-Object { $_.Extension -eq '.pdb' -or (Test-ForbiddenFile -FileName $_.Name) } |
    Remove-Item -Force

$appExe = Join-Path $payload 'Idm.App.exe'
$runtime = Join-Path $payload 'coreclr.dll'
if (-not (Test-Path -LiteralPath $appExe) -or -not (Test-Path -LiteralPath $runtime)) {
    throw "Installer payload is missing Idm.App.exe or the self-contained runtime (coreclr.dll)."
}

$forbidden = @(Get-ChildItem -LiteralPath $payload -Recurse -Force -File |
    Where-Object { Test-ForbiddenFile -FileName $_.Name })
if ($forbidden.Count -gt 0) {
    throw "Installer payload still contains user data or a secret file."
}

$iscc = Get-InnoCompiler
Write-Host "Compiling installer with $iscc"
Invoke-Native -FileName $iscc -Arguments @((Join-Path $repoRoot 'installer\setup.iss'))

$setup = Join-Path $repoRoot 'artifacts\installer\InternetDownloadManager-Setup.exe'
if (-not (Test-Path -LiteralPath $setup)) {
    throw "Installer was not written to $setup."
}

$bytes = (Get-Item -LiteralPath $setup).Length
if ($bytes -lt 5MB) {
    throw "Installer is unexpectedly small ($bytes bytes). The application payload was not packed."
}

Write-Host ("Installer: {0} ({1:N1} MB)" -f $setup, ($bytes / 1MB))
