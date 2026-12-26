# [PowerShell] Build an offline setup from the exact Windows ZIP for this release.
[CmdletBinding()]
param([string]$Compiler, [string]$PortableZip, [string]$OutputDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = '1.11.0'
$expected = '398CE13A746AC4710F0FB560BC0040CB4B5A27522859D8036CD7475261060084'
if (!$PortableZip) { $PortableZip = Join-Path $root "releases\Haptic-for-SteamController-$version-win-x64.zip" }
if (!$OutputDir) { $OutputDir = Join-Path $root 'releases' }
if (!$Compiler) {
    $Compiler = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Inno Setup 6\ISCC.exe')) |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}
if (!$Compiler) { throw 'Install Inno Setup 6.3 or newer or supply -Compiler with the path to ISCC.exe.' }
if ((Get-FileHash -LiteralPath $PortableZip -Algorithm SHA256).Hash -ne $expected) {
    throw "Use the original v$version portable ZIP from the GitHub release. Its SHA-256 must be $expected."
}
$out = [IO.Directory]::CreateDirectory($OutputDir).FullName
$work = [IO.Directory]::CreateDirectory((Join-Path $out ('.build-' + [guid]::NewGuid().ToString('N')))).FullName
$payload = Join-Path $work 'payload'
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $PortableZip).Path, $payload)
    $app = Get-Item -LiteralPath (Join-Path $payload 'Haptic for SteamController.exe')
    if ($app.VersionInfo.FileVersion -ne "$version.0") { throw 'App version does not match installer.' }
    & $Compiler /Q "/DPayload=$payload" "/DAppVersion=$version" "/O$work" (Join-Path $PSScriptRoot 'Haptic.iss')
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }
    $name = "Haptic-for-SteamController-$version-Setup-x64.exe"
    $result = Join-Path $out $name
    Copy-Item -LiteralPath (Join-Path $work $name) -Destination $result -Force
    Get-FileHash -LiteralPath $result -Algorithm SHA256
}
finally {
    $buildDir = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path -Parent $buildDir) -eq $out -and (Split-Path -Leaf $buildDir) -match '^\.build-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $buildDir -Recurse -Force
    }
}
