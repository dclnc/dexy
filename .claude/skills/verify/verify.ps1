# Runs dist\Dexy.exe, saves screenshots under obj\verify, then restores the user's Dexy.
param([string[]]$Click = @())
$ErrorActionPreference = 'Stop'

# powershell -File passes 'a','b' as one string.
$Click = @($Click | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim(" '") } | Where-Object { $_ })
if ($Click -contains 'Start with Windows') { throw 'Start with Windows changes what runs at sign-in, so this script will not press it.' }

$root = (Resolve-Path "$PSScriptRoot\..\..\..").Path
$build = Join-Path $root 'dist\Dexy.exe'
$snap = Join-Path $root 'tests\Snap.ps1'
$out = Join-Path $root ('obj\verify\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$key = 'HKCU\Software\Dexy'
$backup = Join-Path $out 'settings.reg'
if (-not (Test-Path $build)) { throw 'dist\Dexy.exe is missing. Run build.ps1 first.' }
New-Item -ItemType Directory -Force $out | Out-Null

# Start programs from the desktop, not from here: an app that runs this script may see
# a private copy of the registry, and Dexy would inherit it.
$desktop = (New-Object -ComObject Shell.Application).Windows().FindWindowSW(0, 0, 8, [ref]0, 1).Document.Application
function Start-FromDesktop([string]$exe, [string]$arguments, [int]$show = 1) { $desktop.ShellExecute($exe, $arguments, '', 'open', $show) }

function Wait-Until([scriptblock]$cond, [string]$what) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 8000) { if (& $cond) { return }; Start-Sleep -Milliseconds 150 }
    throw "Timed out waiting for: $what"
}
function Get-Dexy { @(Get-Process Dexy -ErrorAction SilentlyContinue) }
function Close-Dexy([string]$exe) {
    if (-not (Get-Dexy)) { return }
    Start-FromDesktop $exe '--quit'
    Wait-Until { -not (Get-Dexy) } 'Dexy to close'
}
function Get-Settings {
    $p = Get-ItemProperty "Registry::$key" -ErrorAction SilentlyContinue
    if (-not $p) { return '' }
    (Get-Item "Registry::$key").Property | Sort-Object | ForEach-Object { "$_=$($p.$_)" } | Out-String
}

$running = Get-Dexy
$userExe = if ($running) { $running[0].Path }
Close-Dexy $build
$before = Get-Settings
if ($before) {
    & reg.exe export $key $backup /y | Out-Null
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $backup)) {
        if ($userExe) { Start-FromDesktop $userExe '--tray' }
        throw 'Could not back up the settings, so nothing was tried.'
    }
}

try {
    Start-FromDesktop $build ''
    Wait-Until { $p = Get-Dexy; $p -and $p[0].MainWindowHandle -ne 0 } 'the Dexy window'
    if ((Get-Dexy)[0].Path -ne $build) { throw 'A different copy of Dexy opened.' }
    & $snap -Out "$out\0-open.png"
    $i = 0
    foreach ($label in $Click) {
        $i++
        & $snap -Click $label -Out ("$out\$i-" + ($label -replace '\W+', '-') + '.png')
    }
} finally {
    try {
        Close-Dexy $build
        # Delete first, so settings only the new build knows about don't stay behind.
        $restore = "/d /c reg delete $key /f"
        if ($before) { $restore += " & reg import `"$backup`"" }
        Start-FromDesktop 'cmd.exe' $restore 0
        Wait-Until { (Get-Settings) -eq $before } 'the settings to be restored'
        Start-Sleep -Milliseconds 300
        if ((Get-Settings) -ne $before) { throw 'The settings changed again after the restore.' }
    } catch {
        Write-Host "RESTORE FAILED: $_ Backup: $backup" -ForegroundColor Red
        throw
    } finally {
        if ($userExe -and -not (Get-Dexy)) { Start-FromDesktop $userExe '--tray' }
    }
}
if ($userExe) { Wait-Until { $p = Get-Dexy; $p -and $p[0].Path -eq $userExe } "the user's Dexy to reopen" }
Get-ChildItem $out -Filter *.png | ForEach-Object FullName
Write-Host 'Settings restored.'
