param([string]$out = 'shot.png', [int]$wait = 3, [string]$arg = '', [int]$winW = 1500, [int]$winH = 900)
Add-Type -AssemblyName System.Drawing.Common
Add-Type -Namespace W -Name U -MemberDefinition @'
public delegate bool EnumProc(IntPtr h, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
[DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int ht, bool repaint);
public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
'@
$exe = 'D:\MyApp\AFM-EST文件管理器\AFM-EST.exe'
if ($arg -eq '__none__') { $p = $null } else { $p = Start-Process -FilePath $exe -ArgumentList $arg -PassThru }
Start-Sleep -Seconds $wait

$procs = @(Get-Process -Name AFM-EST -ErrorAction SilentlyContinue)
$pids = $procs | ForEach-Object { [uint32]$_.Id }
$best = [IntPtr]::Zero; $bestArea = 0
$cb = [W.U+EnumProc]{
    param($h, $l)
    $pid2 = [uint32]0
    [W.U]::GetWindowThreadProcessId($h, [ref]$pid2) | Out-Null
    if ($pids -contains $pid2 -and [W.U]::IsWindowVisible($h)) {
        $r = New-Object W.U+RECT
        [W.U]::GetWindowRect($h, [ref]$r) | Out-Null
        $a = ($r.Right - $r.Left) * ($r.Bottom - $r.Top)
        if ($a -gt $script:bestArea) { $script:bestArea = $a; $script:best = $h }
    }
    return $true
}
[W.U]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
$h = $script:best
if ($h -eq [IntPtr]::Zero) { 'no window'; exit 1 }
[W.U]::ShowWindow($h, 5) | Out-Null
[W.U]::MoveWindow($h, 20, 10, $winW, $winH, $true) | Out-Null
[W.U]::BringWindowToTop($h) | Out-Null
[W.U]::SetWindowPos($h, [IntPtr](-1), 20, 10, $winW, $winH, 0x0040) | Out-Null
[W.U]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 1200
$r = New-Object W.U+RECT
[W.U]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
$bmp = New-Object System.Drawing.Bitmap $w, $ht
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
$path = Join-Path 'D:\MyApp\AFM-EST文件管理器\_shots' $out
$bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
"$path  ${w}x${ht}"


