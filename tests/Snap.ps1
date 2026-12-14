# UI helper: capture the Dexy window to PNG and click inside it (client coords in 96-dpi units).
param([string]$Out, [string]$Click, [string]$Proc = 'Dexy', [switch]$Badge)
Add-Type -AssemblyName System.Drawing
if (-not ('DexyTest.Win' -as [type])) {
Add-Type -Namespace DexyTest -Name Win -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PrintWindow(System.IntPtr h, System.IntPtr dc, uint f);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern System.IntPtr SendMessage(System.IntPtr h, uint m, System.IntPtr w, System.IntPtr l);
[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr h, uint m, System.IntPtr w, System.IntPtr l);
[DllImport("user32.dll")] public static extern uint GetDpiForWindow(System.IntPtr h);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(System.IntPtr cls, string title);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr h);
[DllImport("user32.dll")] static extern System.IntPtr GetDC(System.IntPtr h);
[DllImport("user32.dll")] static extern int ReleaseDC(System.IntPtr h, System.IntPtr dc);
[DllImport("gdi32.dll")] static extern bool BitBlt(System.IntPtr dst, int x, int y, int w, int h, System.IntPtr src, int sx, int sy, int op);
public static bool CaptureDot(System.IntPtr dc, RECT r) {
    var screen = GetDC(System.IntPtr.Zero);
    try {
        // Include layered windows in the small area behind the dot.
        return BitBlt(dc, 0, 0, r.R-r.L, r.B-r.T, screen, r.L, r.T, 0x40CC0020);
    } finally { ReleaseDC(System.IntPtr.Zero, screen); }
}
public struct RECT { public int L, T, R, B; }
'@
}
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
    if ($Badge) { [void][DexyTest.Win]::CaptureDot($dc, $r) }
    else { [void][DexyTest.Win]::PrintWindow($h, $dc, 2) }
    $g.ReleaseHdc($dc); $g.Dispose()
    $bmp.Save($Out); $bmp.Dispose()
}
