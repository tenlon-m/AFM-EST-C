# AFM-EST 文件管理器 - 编译脚本（单文件绿色版，依赖系统自带的 .NET Framework 4.8）
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$csc = Get-ChildItem 'C:\Program Files\dotnet\sdk' -Directory |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName 'Roslyn\bincore\csc.dll' } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'

if (-not (Test-Path $dotnet)) { throw '未找到 dotnet，仅用于调用 Roslyn 编译器' }
if (-not $csc) { throw '未找到 Roslyn 编译器 csc.dll' }

$sources = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | Select-Object -ExpandProperty FullName
$refs = @(
    'mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Drawing.dll',
    'System.Windows.Forms.dll', 'System.IO.Compression.dll',
    'System.IO.Compression.FileSystem.dll', 'System.Management.dll', 'System.Xml.dll'
) | ForEach-Object { '/r:' + (Join-Path $fw $_) }
# WIC 解码（WebP / HEIC 等）：WPF 的图像组件是系统自带程序集，不随 exe 打包
# PresentationFramework + WindowsFormsIntegration 供内置音视频预览（MediaElement 放进 ElementHost）
foreach ($n in 'PresentationCore', 'PresentationFramework', 'WindowsBase', 'System.Xaml', 'WindowsFormsIntegration') {
    $dll = Join-Path $fw "WPF\$n.dll"
    if (-not (Test-Path $dll)) {
        $dll = Get-ChildItem 'C:\Windows\Microsoft.NET\assembly' -Directory -Filter $n -Recurse -ErrorAction SilentlyContinue |
            ForEach-Object { Get-ChildItem $_.FullName -Recurse -Filter "$n.dll" -ErrorAction SilentlyContinue } |
            Select-Object -First 1 -ExpandProperty FullName
    }
    if ($dll -and (Test-Path $dll)) { $refs += '/r:' + $dll } else { throw "未找到 $n.dll" }
}

$exe = Join-Path $root 'AFM-EST.exe'
& $dotnet $csc /nologo /target:winexe /platform:anycpu /nostdlib+ /langversion:7.3 /optimize+ /codepage:65001 `
    ('/win32icon:' + (Join-Path $root 'AFM-EST.ico')) `
    ('/win32manifest:' + (Join-Path $root 'app.manifest')) `
    ('/out:' + $exe) @refs @sources
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

Write-Host ("编译成功: {0}  ({1:N0} KB)" -f $exe, ((Get-Item $exe).Length / 1KB))
