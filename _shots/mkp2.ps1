# 生成 P2 预览测试用的样例文件（docx / xlsx / pptx / 7z / pdf）
$ErrorActionPreference = 'Stop'
$demo = 'D:\MyApp\AFM-EST文件管理器\AFM-EST-data\demo'
$tmp = Join-Path $env:TEMP 'afm-p2src'
if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
New-Item -ItemType Directory -Path $tmp, $demo -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

function New-Zip($srcDir, $outFile) {
    if (Test-Path $outFile) { Remove-Item $outFile -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($srcDir, $outFile)
}

# ---------------- docx ----------------
$d = Join-Path $tmp 'docx'
New-Item -ItemType Directory -Path (Join-Path $d '_rels'), (Join-Path $d 'word') -Force | Out-Null
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>
'@ | Set-Content -LiteralPath (Join-Path $d '[Content_Types].xml') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
'@ | Set-Content -LiteralPath (Join-Path $d '_rels\.rels') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>
<w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>AFM-EST 预览测试文档</w:t></w:r></w:p>
<w:p><w:r><w:t>第一段：这份文档用于验证 docx 内嵌解析是否可用。</w:t></w:r></w:p>
<w:p><w:r><w:t>第二段：支持中文、标点、英文 ABC 与数字 123。</w:t></w:r></w:p>
<w:tbl>
<w:tr><w:tc><w:p><w:r><w:t>项目</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>数值</w:t></w:r></w:p></w:tc></w:tr>
<w:tr><w:tc><w:p><w:r><w:t>大小</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>1.2 MB</w:t></w:r></w:p></w:tc></w:tr>
</w:tbl>
<w:p><w:r><w:t>结束。</w:t></w:r></w:p>
</w:body></w:document>
'@ | Set-Content -LiteralPath (Join-Path $d 'word\document.xml') -Encoding UTF8
New-Zip $d (Join-Path $demo 'sample.docx')

# ---------------- xlsx ----------------
$x = Join-Path $tmp 'xlsx'
New-Item -ItemType Directory -Path (Join-Path $x '_rels'), (Join-Path $x 'xl\_rels'), (Join-Path $x 'xl\worksheets') -Force | Out-Null
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>
'@ | Set-Content -LiteralPath (Join-Path $x '[Content_Types].xml') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
'@ | Set-Content -LiteralPath (Join-Path $x '_rels\.rels') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="销售明细" sheetId="1" r:id="rId1"/></sheets></workbook>
'@ | Set-Content -LiteralPath (Join-Path $x 'xl\workbook.xml') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>
'@ | Set-Content -LiteralPath (Join-Path $x 'xl\_rels\workbook.xml.rels') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="6" uniqueCount="6"><si><t>月份</t></si><si><t>销售额</t></si><si><t>一月</t></si><si><t>二月</t></si><si><t>三月</t></si><si><t>合计</t></si></sst>
'@ | Set-Content -LiteralPath (Join-Path $x 'xl\sharedStrings.xml') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
<row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c></row>
<row r="2"><c r="A2" t="s"><v>2</v></c><c r="B2"><v>12500</v></c></row>
<row r="3"><c r="A3" t="s"><v>3</v></c><c r="B3"><v>9800</v></c></row>
<row r="4"><c r="A4" t="s"><v>4</v></c><c r="B4"><v>15200</v></c></row>
<row r="5"><c r="A5" t="s"><v>5</v></c><c r="B5"><v>37500</v></c></row>
</sheetData></worksheet>
'@ | Set-Content -LiteralPath (Join-Path $x 'xl\worksheets\sheet1.xml') -Encoding UTF8
New-Zip $x (Join-Path $demo 'sample.xlsx')

# ---------------- pptx ----------------
$p = Join-Path $tmp 'pptx'
New-Item -ItemType Directory -Path (Join-Path $p '_rels'), (Join-Path $p 'ppt\slides'), (Join-Path $p 'ppt\_rels') -Force | Out-Null
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/ppt/presentation.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"/><Override PartName="/ppt/slides/slide1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slide+xml"/><Override PartName="/ppt/slides/slide2.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slide+xml"/></Types>
'@ | Set-Content -LiteralPath (Join-Path $p '[Content_Types].xml') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="ppt/presentation.xml"/></Relationships>
'@ | Set-Content -LiteralPath (Join-Path $p '_rels\.rels') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"><p:sldIdLst><p:sldId id="256"/><p:sldId id="257"/></p:sldIdLst></p:presentation>
'@ | Set-Content -LiteralPath (Join-Path $p 'ppt\presentation.xml') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><p:cSld><p:spTree><p:sp><p:txBody>
<a:p><a:r><a:t>AFM-EST 文件管理器</a:t></a:r></a:p>
<a:p><a:r><a:t>第二窗格 + 功能面板</a:t></a:r></a:p>
</p:txBody></p:sp></p:spTree></p:cSld></p:sld>
'@ | Set-Content -LiteralPath (Join-Path $p 'ppt\slides\slide1.xml') -Encoding UTF8
@'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><p:cSld><p:spTree><p:sp><p:txBody>
<a:p><a:r><a:t>支持 7z / rar 内嵌浏览</a:t></a:r></a:p>
<a:p><a:r><a:t>支持 PDF / Office 内容预览</a:t></a:r></a:p>
</p:txBody></p:sp></p:spTree></p:cSld></p:sld>
'@ | Set-Content -LiteralPath (Join-Path $p 'ppt\slides\slide2.xml') -Encoding UTF8
New-Zip $p (Join-Path $demo 'sample.pptx')

# ---------------- pdf（最小合法结构，两页） ----------------
$objs = @(
    '<< /Type /Catalog /Pages 2 0 R >>',
    '<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 5 0 R /Resources << /Font << /F1 6 0 R >> >> >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 7 0 R /Resources << /Font << /F1 6 0 R >> >> >>',
    '<< /Length 62 >>\nstream\nBT /F1 20 Tf 72 760 Td (AFM-EST PDF preview test) Tj ET\nendstream',
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
    '<< /Length 44 >>\nstream\nBT /F1 16 Tf 72 760 Td (Page 2) Tj ET\nendstream'
)
$sb = New-Object System.Text.StringBuilder
[void]$sb.Append("%PDF-1.4`n")
$offsets = @()
for ($i = 0; $i -lt $objs.Count; $i++) {
    $offsets += $sb.Length
    [void]$sb.Append("$($i + 1) 0 obj`n$($objs[$i])`nendobj`n")
}
$xrefPos = $sb.Length
[void]$sb.Append("xref`n0 $($objs.Count + 1)`n0000000000 65535 f `n")
foreach ($o in $offsets) { [void]$sb.Append(('{0:D10} 00000 n ' -f $o) + "`n") }
[void]$sb.Append("trailer`n<< /Size $($objs.Count + 1) /Root 1 0 R /Info 8 0 R >>`nstartxref`n$xrefPos`n%%EOF")
[System.IO.File]::WriteAllText((Join-Path $demo 'sample.pdf'), $sb.ToString(), [System.Text.Encoding]::GetEncoding(28591))

# ---------------- 7z / rar ----------------
$z7 = 'C:\Program Files\7-Zip\7z.exe'
if (Test-Path $z7) {
    & $z7 a -t7z (Join-Path $demo 'sample.7z') (Join-Path $demo 'left.txt') (Join-Path $demo 'a.png') -y | Out-Null
    if (-not (Test-Path (Join-Path $demo 'sample.rar'))) {
        # 7z 不能创建 rar；用 7z 的 zip 容器改名无效，这里跳过
    }
}

Get-ChildItem $demo | Select-Object Name, Length | Format-Table -AutoSize
