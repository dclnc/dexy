# UI helper: capture the Dexy window to PNG and press one of its switches by its label.
param([string]$Out, [string]$Click, [string]$Proc = 'Dexy', [switch]$Border)
Add-Type -AssemblyName System.Drawing
if (-not ('DexyTest.Win' -as [type])) {
Add-Type -Namespace DexyTest -Name Win -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PrintWindow(System.IntPtr h, System.IntPtr dc, uint f);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern System.IntPtr SendMessage(System.IntPtr h, uint m, System.IntPtr w, System.IntPtr l);
[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr h, uint m, System.IntPtr w, System.IntPtr l);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(System.IntPtr cls, string title);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindowEx(System.IntPtr parent, System.IntPtr after, System.IntPtr cls, string title);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr h);
[DllImport("user32.dll")] static extern System.IntPtr GetDC(System.IntPtr h);
[DllImport("user32.dll")] static extern int ReleaseDC(System.IntPtr h, System.IntPtr dc);
[DllImport("gdi32.dll")] static extern bool BitBlt(System.IntPtr dst, int x, int y, int w, int h, System.IntPtr src, int sx, int sy, int op);
public static bool CaptureEdge(System.IntPtr dc, RECT r) {
    var screen = GetDC(System.IntPtr.Zero);
    try {
        // Include layered windows in the thin strip behind one side of the border.
        return BitBlt(dc, 0, 0, r.R-r.L, r.B-r.T, screen, r.L, r.T, 0x40CC0020);
    } finally { ReleaseDC(System.IntPtr.Zero, screen); }
}
public struct RECT { public int L, T, R, B; }
'@
}
if ($Proc -eq 'Dexy') {
    $title = if ($Border) { 'Dexy - Awake' } else { 'Dexy' }
    $h = [DexyTest.Win]::FindWindow([IntPtr]::Zero, $title)
} else {
    $h = (Get-Process $Proc | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1).MainWindowHandle
}
if (-not $h -or -not [DexyTest.Win]::IsWindowVisible($h)) { throw 'Dexy window not found' }
if ($Click) {
    $switch = [DexyTest.Win]::FindWindowEx($h, [IntPtr]::Zero, [IntPtr]::Zero, $Click)
    if ($switch -eq [IntPtr]::Zero) { throw "No switch named $Click" }
    [void][DexyTest.Win]::SendMessage($switch, 0xF5, [IntPtr]0, [IntPtr]0) # BM_CLICK
}
if ($Out) {
    Start-Sleep -Milliseconds 400 # let the toggle animation finish
    $r = New-Object DexyTest.Win+RECT; [void][DexyTest.Win]::GetWindowRect($h, [ref]$r)
    $bmp = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
    if ($Border) { [void][DexyTest.Win]::CaptureEdge($dc, $r) }
    else { [void][DexyTest.Win]::PrintWindow($h, $dc, 2) }
    $g.ReleaseHdc($dc); $g.Dispose()
    $bmp.Save($Out); $bmp.Dispose()
}
