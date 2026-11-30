param([string]$title = '', [string]$text = '', [switch]$check)
Add-Type -AssemblyName System.Drawing.Common
Add-Type -Namespace C -Name U -MemberDefinition @'
public delegate bool EnumProc(IntPtr h, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, int d, System.UIntPtr e);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
'@
$script:dlg = [IntPtr]::Zero
$cbw = [C.U+EnumProc]{
    param($h, $l)
    if ([C.U]::IsWindowVisible($h)) {
        $sb = New-Object System.Text.StringBuilder 512
        [C.U]::GetWindowText($h, $sb, 512) | Out-Null
        if ($sb.ToString() -like "*$title*") { $script:dlg = $h }
    }
    return $true
}
[C.U]::EnumWindows($cbw, [IntPtr]::Zero) | Out-Null
if ($script:dlg -eq [IntPtr]::Zero) { 'no dialog'; exit 1 }
[C.U]::SetForegroundWindow($script:dlg) | Out-Null
Start-Sleep -Milliseconds 300

$script:target = [IntPtr]::Zero
$cbc = [C.U+EnumProc]{
    param($h, $l)
    $sb = New-Object System.Text.StringBuilder 512
    [C.U]::GetWindowText($h, $sb, 512) | Out-Null
    if ($sb.ToString() -like "*$text*") { $script:target = $h }
    return $true
}
[C.U]::EnumChildWindows($script:dlg, $cbc, [IntPtr]::Zero) | Out-Null
if ($script:target -eq [IntPtr]::Zero) { "no control: $text"; exit 2 }

$r = New-Object C.U+RECT
[C.U]::GetWindowRect($script:target, [ref]$r) | Out-Null
$x = [int](($r.Left + $r.Right) / 2); $y = [int](($r.Top + $r.Bottom) / 2)
[C.U]::SetCursorPos($x, $y) | Out-Null
Start-Sleep -Milliseconds 120
[C.U]::mouse_event(0x0002, 0, 0, 0, [System.UIntPtr]::Zero)
[C.U]::mouse_event(0x0004, 0, 0, 0, [System.UIntPtr]::Zero)
"clicked '$text' at $x,$y"
