# UI helper: capture the Dexy window to PNG and click inside it (client coords in 96-dpi units).
param([string]$Out, [string]$Click, [string]$Proc = 'Dexy', [switch]$Badge)
Add-Type -AssemblyName System.Drawing
Add-Type -Namespace DexyTest -Name Win -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PrintWindow(System.IntPtr h, System.IntPtr dc, uint f);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern System.IntPtr SendMessage(System.IntPtr h, uint m, System.IntPtr w, System.IntPtr l);
[DllImport("user32.dll")] public static extern uint GetDpiForWindow(System.IntPtr h);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(System.IntPtr cls, string title);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr h);
public struct RECT { public int L, T, R, B; }
'@
if ($Proc -eq 'Dexy') {
    $title = if ($Badge) { 'Dexy - Awake' } else { 'Dexy' }
    $h = [DexyTest.Win]::FindWindow([IntPtr]::Zero, $title)
} else {
    $h = (Get-Process $Proc | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1).MainWindowHandle
}
if (-not $h -or -not [DexyTest.Win]::IsWindowVisible($h)) { throw 'Dexy window not found' }
$scale = [DexyTest.Win]::GetDpiForWindow($h) / 96.0
if ($Click) {
    $x, $y = $Click -split ',' | ForEach-Object { [int]([double]$_ * $scale) }
    $lp = [IntPtr](($y -shl 16) -bor $x)
    [void][DexyTest.Win]::SendMessage($h, 0x200, [IntPtr]0, $lp) # move
    [void][DexyTest.Win]::SendMessage($h, 0x201, [IntPtr]1, $lp) # down
    [void][DexyTest.Win]::SendMessage($h, 0x202, [IntPtr]0, $lp) # up
    [void][DexyTest.Win]::SendMessage($h, 0x200, [IntPtr]0, [IntPtr]([int](5 * $scale) * 65537)) # move away
}
if ($Out) {
    Start-Sleep -Milliseconds 400 # let the toggle animation finish
    $r = New-Object DexyTest.Win+RECT; [void][DexyTest.Win]::GetWindowRect($h, [ref]$r)
    $bmp = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
    [void][DexyTest.Win]::PrintWindow($h, $dc, 2); $g.ReleaseHdc($dc); $g.Dispose()
    $bmp.Save($Out); $bmp.Dispose()
}
