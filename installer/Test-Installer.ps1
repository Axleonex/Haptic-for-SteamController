# [PowerShell] Use a clean Windows account. Temporarily registers the actual
# per-user installer, checks both shortcuts and removes only this test install.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$TestRoot, [string]$SetupFile)
$ErrorActionPreference = 'Stop'
$name = 'Haptic for SteamController'
$version = '1.11.0'
if (!$SetupFile) {
    $SetupFile = Join-Path (Split-Path -Parent $PSScriptRoot) "releases\Haptic-for-SteamController-$version-Setup-x64.exe"
}
$setup = (Get-Item -LiteralPath $SetupFile).FullName
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) "$name.lnk"
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) "$name.lnk"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Axleonex.HapticForSteamController_is1'
$preferences = Join-Path $env:LOCALAPPDATA "$name\preferences.txt"
function Get-PreferencesDigest {
    if (Test-Path -LiteralPath $preferences) { return (Get-FileHash -LiteralPath $preferences).Hash }
    return 'absent'
}
$initial = Get-PreferencesDigest
foreach ($path in @($menu,$desktop,$key,"$env:LOCALAPPDATA\Programs\$name",$TestRoot)) {
    if (Test-Path -LiteralPath $path) { throw "Already exists. Refusing to change $path" }
}
if (Get-Process -Name $name,'RiftPulse' -ErrorAction SilentlyContinue) { throw 'Close Haptic or RiftPulse first.' }
$test = [IO.Directory]::CreateDirectory($TestRoot).FullName
$folder = Join-Path $test 'Test install'
$exe = Join-Path $folder "$name.exe"
$uninstaller = Join-Path $folder 'unins000.exe'
$shell = New-Object -ComObject WScript.Shell
function Invoke-TestProcess([string]$File, [string]$Arguments) {
    $p = Start-Process -FilePath $File -ArgumentList $Arguments -WindowStyle Hidden -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "$File exited with $($p.ExitCode)" }
}
function Assert-ShortcutTarget([string]$Link) {
    if (!(Test-Path -LiteralPath $Link)) { throw "Missing $Link" }
    $shortcut = $shell.CreateShortcut($Link)
    if ($shortcut.TargetPath -ne $exe -or $shortcut.WorkingDirectory -ne $folder) { throw "Wrong target in $Link" }
}
$flags = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
try {
    Invoke-TestProcess $setup "$flags /DIR=""$folder"" /TASKS="""" /LOG=""$test\install.log"""
    $info = Get-ItemProperty -LiteralPath $key
    if ($info.DisplayVersion -ne $version -or $info.InstallLocation.TrimEnd('\') -ne $folder) {
        throw 'Unexpected Installed apps entry'
    }
    Assert-ShortcutTarget $menu
    if (Test-Path -LiteralPath $desktop) { throw 'Desktop opt-out failed' }
    if ((Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ne "$version.0") { throw 'Wrong installed version' }
    if ((Get-ChildItem -LiteralPath "$folder\Notices" -File).Count -ne 3) { throw 'Missing runtime notices' }
    $guide = Join-Path $folder 'DualSense setup.txt'
    $hash = (Get-FileHash -LiteralPath $guide).Hash
    Write-Output "Installed app SHA-256 $((Get-FileHash -LiteralPath $exe).Hash)"
    Write-Output "Installed guide SHA-256 $hash"
    Write-Output 'PASS  Per-user registration, app version, notices, Start menu and desktop opt-out'
    Set-Content -LiteralPath $guide -Value 'Repair test'
    Invoke-TestProcess $setup "$flags /DIR=""$folder"" /TASKS=""desktopicon"" /LOG=""$test\repair.log"""
    Assert-ShortcutTarget $menu
    Assert-ShortcutTarget $desktop
    if ((Get-FileHash -LiteralPath $guide).Hash -ne $hash) { throw 'Repair failed' }
    Write-Output 'PASS  In-place reinstall restores the guide and creates the requested desktop shortcut'
    Invoke-TestProcess $exe "--check ""$test\checks.txt"""
    $checks = (Select-String -LiteralPath "$test\checks.txt" -Pattern '^PASS').Count
    if ($checks -lt 1) { throw 'No app checks ran' }
    Write-Output "PASS  Installed app passed $checks checks"
}
finally {
    if ((Test-Path -LiteralPath $key) -and (Test-Path -LiteralPath $uninstaller)) {
        $registration = Get-ItemProperty -LiteralPath $key
        if ($registration.InstallLocation.TrimEnd('\') -ne $folder -or
            $registration.UninstallString.Trim('"') -ne $uninstaller) { throw 'Refusing to remove a different installation' }
        Invoke-TestProcess $uninstaller "$flags /LOG=""$test\uninstall.log"""
    }
}
foreach ($path in @($menu,$desktop,$key,$exe,$uninstaller,$guide)) {
    if (Test-Path -LiteralPath $path) { throw "Uninstall left $path" }
}
if ((Get-PreferencesDigest) -ne $initial) { throw 'User preferences changed' }
Write-Output 'PASS  Removal cleared shortcuts, registration and program files. Preferences unchanged.'
