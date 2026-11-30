param([string]$out = 'x.png', [int]$wait = 3, [string]$arg = '', [string]$title = '复制')
Add-Type -AssemblyName System.Drawing.Common
Add-Type -Namespace X -Name U -MemberDefinition @'
public delegate bool EnumProc(IntPtr h, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
'@
$exe = 'D:\MyApp\AFM-EST文件管理器\AFM-EST.exe'
if ($arg -ne '__none__') { Start-Process -FilePath $exe -ArgumentList $arg | Out-Null }
Start-Sleep -Seconds $wait

$procs = @(Get-Process -Name AFM-EST -ErrorAction SilentlyContinue)
$pids = @($procs | ForEach-Object { [uint32]$_.Id })
$script:hit = [IntPtr]::Zero
$cb = [X.U+EnumProc]{
    param($h, $l)
    $pid2 = [uint32]0
    [X.U]::GetWindowThreadProcessId($h, [ref]$pid2) | Out-Null
    if (($pids -contains $pid2) -and [X.U]::IsWindowVisible($h)) {
        $sb = New-Object System.Text.StringBuilder 512
        [X.U]::GetWindowText($h, $sb, 512) | Out-Null
        if ($sb.ToString() -like "*$title*") { $script:hit = $h }
    }
    return $true
}
[X.U]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
$h = $script:hit
if ($h -eq [IntPtr]::Zero) { 'no window'; exit 1 }
[X.U]::BringWindowToTop($h) | Out-Null
[X.U]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0043) | Out-Null
[X.U]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 700
$r = New-Object X.U+RECT
[X.U]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
$bmp = New-Object System.Drawing.Bitmap $w, $ht
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
$path = Join-Path 'D:\MyApp\AFM-EST文件管理器\_shots' $out
$bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
"$path  ${w}x${ht}  at $($r.Left),$($r.Top)"
