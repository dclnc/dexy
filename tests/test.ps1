# End-to-end test: silent install, app behaviour, upgrade, silent uninstall and cleanup.
# Run: powershell -ExecutionPolicy Bypass -File tests\test.ps1 [-KeepInstalled] [-Window]
param([switch]$KeepInstalled, [switch]$Window)
$ErrorActionPreference = 'Stop'
Add-Type -Namespace DexyTest -Name Power -MemberDefinition @'
[DllImport("powrprof.dll")]
static extern uint CallNtPowerInformation(int level, System.IntPtr inBuf, uint inLen, out uint outBuf, uint outLen);
// SystemExecutionState (16): aggregate ES_* flags currently requested on this machine.
public static uint State() { uint v; CallNtPowerInformation(16, System.IntPtr.Zero, 0, out v, 4); return v; }
'@

$ES_SYSTEM_REQUIRED = 0x1
$ES_DISPLAY_REQUIRED = 0x2

# Count of processes holding display / system requests is not exposed without admin, so
# tests compare the aggregate flags before and after Dexy toggles.
function Get-AwakeFlags { [DexyTest.Power]::State() -band 0x3 }

$root = Split-Path $PSScriptRoot -Parent
$setup = Join-Path $root 'dist\DexySetup.exe'
$dir = Join-Path $env:LOCALAPPDATA 'Programs\Dexy'
$app = Join-Path $dir 'Dexy.exe'
$uninstaller = Join-Path $dir 'Uninstall.exe'
$lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Dexy.lnk'
$uninstKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Dexy'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$settingsKey = 'HKCU:\Software\Dexy'

$script:fail = 0
function Check([string]$name, [bool]$ok) {
    if ($ok) { Write-Host "  PASS  $name" -ForegroundColor Green }
    else { Write-Host "  FAIL  $name" -ForegroundColor Red; $script:fail++ }
}
function WaitFor([scriptblock]$cond, [int]$ms = 8000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $ms) { if (& $cond) { return $true }; Start-Sleep -Milliseconds 150 }
    return [bool](& $cond)
}
function DexyProcs { @(Get-Process Dexy -ErrorAction SilentlyContinue) }
function SavedAwake { (Get-ItemProperty $settingsKey -ErrorAction SilentlyContinue).Awake }
function RunValue { (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).Dexy }
Add-Type -Namespace DexyTest -Name Border -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)]
static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
[DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
struct Rect { public int Left, Top, Right, Bottom; }
[DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect bounds);
[DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, out Rect area, uint flags);
[DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out int key, out byte alpha, out int flags);
[DllImport("user32.dll", EntryPoint = "SystemParametersInfo")] static extern bool SetParameter(uint action, uint param, IntPtr value, uint flags);
[DllImport("user32.dll", EntryPoint = "SystemParametersInfo")] static extern bool GetParameter(uint action, uint param, out int value, uint flags);
public static bool UiEffects() { int on; GetParameter(0x103E, 0, out on, 0); return on != 0; } // SPI_GETUIEFFECTS
[DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint ms, out IntPtr result);
// Menu animation only counts while UI effects are on. Nothing is saved to the profile, and
// Windows only tells other apps about saved changes, so tell them here.
public static void SetAnimation(bool effects, bool menus) {
    SetParameter(0x103F, 0, (IntPtr)(effects ? 1 : 0), 0); // SPI_SETUIEFFECTS
    SetParameter(0x1003, 0, (IntPtr)(menus ? 1 : 0), 0); // SPI_SETMENUANIMATION
    IntPtr result;
    SendMessageTimeout((IntPtr)0xFFFF, 0x1A, (IntPtr)0x1003, IntPtr.Zero, 2, 1000, out result); // WM_SETTINGCHANGE to every window
}
static System.Collections.Generic.List<IntPtr> Visible() {
    var found = new System.Collections.Generic.List<IntPtr>();
    IntPtr hwnd = IntPtr.Zero;
    while ((hwnd = FindWindowEx(IntPtr.Zero, hwnd, null, "Dexy - Awake")) != IntPtr.Zero)
        if (IsWindowVisible(hwnd)) found.Add(hwnd);
    return found;
}
public static int Count() { return Visible().Count; }
// The styles every visible edge has.
public static int Styles() {
    int styles = Count() == 0 ? 0 : -1;
    foreach (var hwnd in Visible()) styles &= GetWindowLong(hwnd, -20);
    return styles;
}
// One thin edge along each side of the work area, and nothing over the middle.
public static bool FramesWorkArea() {
    Rect area;
    if (!SystemParametersInfo(0x30, 0, out area, 0)) return false; // SPI_GETWORKAREA
    int top = 0, bottom = 0, left = 0, right = 0;
    foreach (var hwnd in Visible()) {
        Rect e;
        GetWindowRect(hwnd, out e);
        int w = e.Right - e.Left, h = e.Bottom - e.Top;
        if (e.Left < area.Left || e.Top < area.Top || e.Right > area.Right || e.Bottom > area.Bottom || Math.Min(w, h) > 3) return false;
        if (w == area.Right - area.Left) { if (e.Top == area.Top) top++; if (e.Bottom == area.Bottom) bottom++; }
        else if (h >= area.Bottom - area.Top - 40) { if (e.Left == area.Left) left++; if (e.Right == area.Right) right++; }
    }
    return top == 1 && bottom == 1 && left == 1 && right == 1;
}
// Opacity of the first edge, 0 to 255.
public static int Opacity() {
    int key, flags; byte alpha;
    var edges = Visible();
    return edges.Count > 0 && GetLayeredWindowAttributes(edges[0], out key, out alpha, out flags) ? alpha : -1;
}
'@
Add-Type -AssemblyName System.Windows.Forms

# Stop any dev copy so the test starts from a known state.
if (DexyProcs) { Start-Process (Join-Path $root 'dist\Dexy.exe') '--quit'; [void](WaitFor { -not (DexyProcs) }) }
$baseline = Get-AwakeFlags

Write-Host 'Install'
$p = Start-Process $setup '/S' -Wait -PassThru
Check 'setup exits 0' ($p.ExitCode -eq 0)
Check 'Dexy.exe installed' (Test-Path $app)
Check 'Uninstall.exe installed' (Test-Path $uninstaller)
Check 'Start menu shortcut' (Test-Path $lnk)
$target = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk).TargetPath
Check 'shortcut points at Dexy.exe' ($target -eq $app)
$u = Get-ItemProperty $uninstKey -ErrorAction SilentlyContinue
Check 'Apps & features entry' ($u -and $u.DisplayName -eq 'Dexy' -and $u.QuietUninstallString -like "*Uninstall.exe*/S")

Write-Host 'Run'
# Simulate a primary instance that has claimed its mutex but is still loading.
$instance = [Threading.Mutex]::new($false, 'Local\Dexy-6f1c2a.Instance')
try {
    $sender = Start-Process $app '--quit' -PassThru
    Check 'quit waits for startup' (-not $sender.WaitForExit(500))
    $eventHandle = [Threading.EventWaitHandle]::new($false, 'AutoReset', 'Local\Dexy-6f1c2a.Quit')
    try {
        Check 'quit delivered after startup' ($eventHandle.WaitOne(5000))
        Check 'sender exits successfully' ($sender.WaitForExit(5000) -and $sender.ExitCode -eq 0)
    } finally { $eventHandle.Dispose() }
} finally { $instance.Dispose() }

Start-Process $app '--tray'
Check 'starts in tray' (WaitFor { (DexyProcs).Count -eq 1 })
Start-Sleep -Milliseconds 500
Start-Process $app '--tray'; Start-Sleep -Milliseconds 800
Check 'single instance' ((DexyProcs).Count -eq 1)

& $app --on
Check 'on: display kept awake' (WaitFor { (Get-AwakeFlags) -band $ES_DISPLAY_REQUIRED } 3000)
Check 'on: system kept awake' ((Get-AwakeFlags) -band $ES_SYSTEM_REQUIRED)
Check 'on: state saved' (WaitFor { (SavedAwake) -eq 1 })
# Topmost, transparent, tool window, layered and no activation.
$borderStyles = 0x080800A8
Check 'on: visible click-through border' (WaitFor { [DexyTest.Border]::Count() -eq 4 -and ([DexyTest.Border]::Styles() -band $borderStyles) -eq $borderStyles })
Check 'on: border frames the screen and clears the taskbar' ([DexyTest.Border]::FramesWorkArea())
$seen = 1..15 | ForEach-Object { [DexyTest.Border]::Opacity(); Start-Sleep -Milliseconds 150 } | Measure-Object -Minimum -Maximum
Check ('on: border stays faint ({0} to {1} of 255)' -f $seen.Minimum, $seen.Maximum) ($seen.Minimum -gt 0 -and $seen.Maximum -lt 180)
$animated = [Windows.Forms.SystemInformation]::IsMenuAnimationEnabled
Check "on: border pulses only if Windows animates (animates: $animated)" (($seen.Maximum -gt $seen.Minimum) -eq $animated)
function BorderMoves { @(1..8 | ForEach-Object { [DexyTest.Border]::Opacity(); Start-Sleep -Milliseconds 150 } | Select-Object -Unique).Count -gt 1 }
$effects = [DexyTest.Border]::UiEffects()
try {
    foreach ($on in (-not $animated), $animated) {
        [DexyTest.Border]::SetAnimation($true, $on)
        $now = [Windows.Forms.SystemInformation]::IsMenuAnimationEnabled
        Check "on: border follows animation turned to $on (Windows says $now)" ($now -eq $on -and (WaitFor { (BorderMoves) -eq $on } 5000))
    }
} finally { [DexyTest.Border]::SetAnimation($effects, $animated) }

& $app --off
Check 'off: request released' (WaitFor { (Get-AwakeFlags) -eq $baseline } 3000)
Check 'off: state saved' (WaitFor { (SavedAwake) -eq 0 })
Check 'off: border hidden' (WaitFor { [DexyTest.Border]::Count() -eq 0 })

& $app --on
[void](WaitFor { (SavedAwake) -eq 1 })
[void](WaitFor { (Get-AwakeFlags) -band $ES_DISPLAY_REQUIRED } 3000)
& $app --quit
Check 'quit exits' (WaitFor { -not (DexyProcs) })
Check 'quit releases request' (WaitFor { (Get-AwakeFlags) -eq $baseline } 3000)
Check 'quit preserves On' ((Get-ItemProperty $settingsKey).Awake -eq 1)
$p = Start-Process $app '--off' -PassThru
Check 'off while stopped exits' ($p.WaitForExit(5000) -and $p.ExitCode -eq 0)
Check 'off while stopped clears saved On' ((Get-ItemProperty $settingsKey).Awake -eq 0)
Start-Process $app '--toggle'
Check 'toggle from stopped saves On' (WaitFor { (Get-ItemProperty $settingsKey).Awake -eq 1 })
& $app --quit
Check 'toggle instance exits' (WaitFor { -not (DexyProcs) })
Start-Process $app '--tray'
Check 'restart restores On' (WaitFor { (Get-AwakeFlags) -band $ES_DISPLAY_REQUIRED } 5000)
Check 'restart restores border' (WaitFor { [DexyTest.Border]::Count() -eq 4 })
$p0 = DexyProcs | Select-Object -First 1
Check ('idle memory < 40 MB ({0:N1} MB)' -f ($p0.WorkingSet64 / 1MB)) ($p0.WorkingSet64 -lt 40MB)
# Windows counts CPU time in steps of about 16 ms, so a short sample would be mostly noise.
# Animation is on so that this covers the pulsing border.
try {
    [DexyTest.Border]::SetAnimation($true, $true)
    Check 'border pulses for the CPU check' (WaitFor { BorderMoves } 5000)
    $p0.Refresh(); $cpu0 = $p0.TotalProcessorTime; Start-Sleep 9; $p0.Refresh()
    $cpuMs = ($p0.TotalProcessorTime - $cpu0).TotalMilliseconds
    Check "idle CPU under 2% of a core ($cpuMs ms over 9 s)" ($cpuMs -lt 150)
} finally { [DexyTest.Border]::SetAnimation($effects, $animated) }

& $app --quit
[void](WaitFor { -not (DexyProcs) })
Set-ItemProperty $settingsKey ScreenOff 1
Start-Process $app '--tray'
Check 'screen may turn off: only system kept awake' (WaitFor { (Get-AwakeFlags) -eq ($baseline -bor $ES_SYSTEM_REQUIRED) } 5000)
& $app --quit
[void](WaitFor { -not (DexyProcs) })
Set-ItemProperty $settingsKey ScreenOff 0
Start-Process $app '--tray'
Check 'screen kept on again' (WaitFor { (Get-AwakeFlags) -band $ES_DISPLAY_REQUIRED } 5000)
$p0 = DexyProcs | Select-Object -First 1

if ($Window) {
    # Interactive desktop only. Keep the tray-only startup budget check above independent.
    Write-Host 'Window'
    $views = (New-Item -ItemType Directory -Force "$root\obj\window-test").FullName
    $snap = Join-Path $PSScriptRoot 'Snap.ps1'
    & $app --off
    Check 'start from off' (WaitFor { (Get-ItemProperty $settingsKey).Awake -eq 0 })
    Start-Process $lnk
    Check 'shortcut opens tray instance' (WaitFor { $p0.Refresh(); $p0.MainWindowHandle -ne 0 })
    & $snap -Out "$views\off.png"
    & $snap -Click 'Keep awake' -Out "$views\on.png"
    Check 'switch requests display and system' (WaitFor { (Get-AwakeFlags) -eq 3 })
    Check 'switch saves On' ((Get-ItemProperty $settingsKey).Awake -eq 1)
    & $snap -Click 'Let the screen turn off' -Out "$views\screen-off.png"
    Check 'screen switch releases only the display' (WaitFor { (Get-AwakeFlags) -eq ($baseline -bor $ES_SYSTEM_REQUIRED) })
    Check 'screen switch saved' ((Get-ItemProperty $settingsKey).ScreenOff -eq 1)
    & $snap -Click 'Let the screen turn off'
    Check 'screen switch keeps the display on again' (WaitFor { (Get-AwakeFlags) -eq 3 })
    & $snap -Click 'Show border while on'
    Check 'border hides without releasing power' (WaitFor { [DexyTest.Border]::Count() -eq 0 -and (Get-AwakeFlags) -eq 3 })
    & $snap -Click 'Show border while on'
    Check 'border restored' (WaitFor { [DexyTest.Border]::Count() -eq 4 })
    $hwnd = [DexyTest.Win]::FindWindow([IntPtr]::Zero, 'Dexy')
    [void][DexyTest.Win]::PostMessage($hwnd, 0x100, [IntPtr]27, [IntPtr]1)
    Check 'Escape hides window' (WaitFor { -not [DexyTest.Win]::IsWindowVisible($hwnd) })
    Check 'hidden window keeps power request' ((Get-AwakeFlags) -eq 3)
    Start-Process $lnk
    Check 'shortcut reopens same instance' (WaitFor { [DexyTest.Win]::IsWindowVisible($hwnd) })
    & $snap -Out "$views\reopened.png"
    & $snap -Click 'Keep awake'
    Check 'switch turns off again' (WaitFor { (Get-ItemProperty $settingsKey).Awake -eq 0 -and (Get-AwakeFlags) -eq $baseline })
    & $snap -Out "$views\returned.png"
}

Write-Host 'Upgrade (reinstall while running, startup enabled)'
# A fresh profile (e.g. a CI runner) may not have the Run key yet.
if (-not (Test-Path $runKey)) { New-Item $runKey | Out-Null }
Set-ItemProperty $runKey Dexy '"C:\old\place\Dexy.exe" --tray'
New-Item (Join-Path $dir 'stale-old-file.dll') -Force | Out-Null
$p = Start-Process $setup '/S' -Wait -PassThru
Check 'reinstall exits 0' ($p.ExitCode -eq 0)
Check 'running app was closed' (-not (DexyProcs))
Check 'stale files removed' (-not (Test-Path (Join-Path $dir 'stale-old-file.dll')))
Check 'startup entry retargeted' ((RunValue) -eq "`"$app`" --tray")
Start-Process $app '--tray'; [void](WaitFor { (DexyProcs).Count -eq 1 })

Write-Host 'Uninstall'
if ($KeepInstalled) { Write-Host '  (skipped: -KeepInstalled)'; if ($script:fail) { exit 1 } else { exit 0 } }
New-Item (Join-Path $env:APPDATA 'Dexy\leftover.txt') -Force | Out-Null
$p = Start-Process $uninstaller '/S' -Wait -PassThru
Check 'uninstaller hands off and exits 0' ($p.ExitCode -eq 0)
Check 'install folder removed' (WaitFor { -not (Test-Path $dir) } 15000)
Check 'app stopped' (-not (DexyProcs))
Check 'awake request released' ((Get-AwakeFlags) -eq $baseline)
Check 'Start menu shortcut removed' (-not (Test-Path $lnk))
Check 'Apps & features entry removed' (-not (Test-Path $uninstKey))
Check 'settings removed' (-not (Test-Path $settingsKey))
Check 'startup entry removed' (-not (RunValue))
Check 'legacy files removed' (-not (Test-Path (Join-Path $env:APPDATA 'Dexy')))
Check 'temp uninstaller self-deleted' (WaitFor { -not (Get-ChildItem $env:TEMP -Filter 'Dexy-Uninstall-*.exe' -ErrorAction SilentlyContinue) } 8000)

if ($script:fail) { Write-Host "$script:fail check(s) failed" -ForegroundColor Red; exit 1 }
Write-Host 'All checks passed' -ForegroundColor Green
