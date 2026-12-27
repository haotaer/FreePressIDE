<#
  OpenDCL → FDCL 迁移助手（只动 LSP 里的函数名拼写，不改逻辑）。

  做什么：
    1. 把 LSP 里手写/旧资料常见的下划线拼写 dcl_Form_Show、dcl_Control_SetText
       规范成官方连字符拼写（dcl-Form-Show、dcl-Control-SetText），fdcl_xxx 规范成 fdcl:xxx；
       名字不认识的只报告、不改。
    2. 扫描 .odcl / .dcl 界面文件，判断属于「二进制 akz（运行时可直接加载）」
       「明文 v9（当前不支持，需要先另存）」还是「DCL 文本（原生支持）」。
    3. 扫出 OnCancelClose 等需要人工确认的迁移点，输出一份迁移报告。

  不做什么：不重写事件回调和控件取值写法，不把 dcl-* 强行换成 fdcl:*（两者参数约定不完全相同，
  需要人工按 docs\FDCL-MIGRATION.md 的对照表决定）。

  用法：
    pwsh -File tools\fdcl-migrate.ps1 -Path D:\MyLispProject                 # 预演，不写盘
    pwsh -File tools\fdcl-migrate.ps1 -Path D:\MyLispProject -Apply          # 写回，并留 .bak
    pwsh -File tools\fdcl-migrate.ps1 -Path a.lsp -Report D:\migrate.md      # 同时输出 Markdown 报告
#>
param(
    [Parameter(Mandatory = $true)]
    [string[]]$Path,
    [switch]$Apply,
    [string]$Report = '',
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'

# ---- 1) 名字规范化表 ----
$canonical = @{}   # key: 全小写、'-'/'_' 统一成 '-' → 官方拼写
function Add-Name([string]$name) {
    if (-not $name) { return }
    $key = ($name.ToLowerInvariant() -replace ':', '-' -replace '_', '-')
    if (-not $canonical.ContainsKey($key)) { $canonical[$key] = $name }
}

$openDclTsv = Join-Path $RepoRoot 'src\Core\Data\OpenDclFunctions.tsv'
if (Test-Path $openDclTsv) {
    foreach ($line in (Get-Content $openDclTsv -Encoding UTF8 | Select-Object -Skip 1)) {
        $n = ($line -split "`t")[0].Trim()
        if ($n -match '^dcl-[A-Za-z0-9-]+$') { Add-Name $n }
    }
}
$fdclTsv = Join-Path $RepoRoot 'src\Core\Data\FdclFunctions.tsv'
if (Test-Path $fdclTsv) {
    foreach ($line in (Get-Content $fdclTsv -Encoding UTF8 | Select-Object -Skip 1)) {
        $n = ($line -split "`t")[0].Trim()
        if ($n -match '^fdcl[:\-][A-Za-z0-9\-:]+$') { Add-Name $n }
    }
}
"规范化表：$($canonical.Count) 个官方函数名"

# ---- 2) 收集输入文件 ----
$lspFiles = New-Object System.Collections.Generic.List[string]
$dclFiles = New-Object System.Collections.Generic.List[string]
$odclFiles = New-Object System.Collections.Generic.List[string]
foreach ($p in $Path) {
    if (-not (Test-Path -LiteralPath $p)) { Write-Warning "路径不存在：$p"; continue }
    $item = Get-Item -LiteralPath $p
    if ($item.PSIsContainer) {
        $files = Get-ChildItem -LiteralPath $item.FullName -Recurse -File | Where-Object { $_.FullName -notmatch '\\(\.git|node_modules|bin|obj)\\' }
        foreach ($f in $files) {
            switch ($f.Extension.ToLowerInvariant()) {
                '.lsp' { $lspFiles.Add($f.FullName) }
                '.dcl' { $dclFiles.Add($f.FullName) }
                '.odcl' { $odclFiles.Add($f.FullName) }
            }
        }
    } else {
        switch ($item.Extension.ToLowerInvariant()) {
            '.lsp' { $lspFiles.Add($item.FullName) }
            '.dcl' { $dclFiles.Add($item.FullName) }
            '.odcl' { $odclFiles.Add($item.FullName) }
        }
    }
}

$reportLines = New-Object System.Collections.Generic.List[string]
$changedFiles = 0; $changedNames = 0
$unknownNames = New-Object System.Collections.Generic.List[string]
$cancelCloseHits = New-Object System.Collections.Generic.List[string]

foreach ($file in $lspFiles) {
    $text = [System.IO.File]::ReadAllText($file)
    $fileChanged = $false
    $original = $text

    # dcl_xxx / dcl-xxx / fdcl_xxx / fdcl-xxx 统一按规范化表改名（区分大小写保持官方写法）
    $callback = [System.Text.RegularExpressions.MatchEvaluator]{
        param($m)
        $token = $m.Value
        $key = $token.ToLowerInvariant() -replace ':', '-' -replace '_', '-'
        if ($canonical.ContainsKey($key)) {
            $official = $canonical[$key]
            if ($official -cne $token) { return $official }
            return $token
        }
        if ($token -match '^dcl_' -or $token -match '^fdcl_') {
            if (-not $unknownNames.Contains($token)) { $unknownNames.Add($token) }
        }
        return $token
    }
    $pattern = '(?<![A-Za-z0-9_-])(?:dcl|fdcl)[:_-][A-Za-z0-9][A-Za-z0-9_-]*'
    $newText = [regex]::Replace($text, $pattern, $callback)
    if ($newText -cne $original) {
        $cnt = 0
        $ms = [regex]::Matches($original, $pattern)
        foreach ($mm in $ms) {
            $k = $mm.Value.ToLowerInvariant() -replace ':', '-' -replace '_', '-'
            if ($canonical.ContainsKey($k) -and $canonical[$k] -cne $mm.Value) { $cnt++ }
        }
        $changedNames += $cnt
        $fileChanged = $true
        $reportLines.Add("- ``$file``：规范化 $cnt 处函数名拼写")
        if ($Apply) {
            $bak = $file + '.bak'
            if (-not (Test-Path -LiteralPath $bak)) { [System.IO.File]::WriteAllText($bak, $original, (New-Object System.Text.UTF8Encoding($false))) }
            [System.IO.File]::WriteAllText($file, $newText, (New-Object System.Text.UTF8Encoding($false)))
        }
    }
    $text = $newText
    if ($text -match 'OnCancelClose') {
        $cancelCloseHits.Add($file)
    }
    if ($fileChanged) { $changedFiles++ }
}

# ---- 3) 界面文件体检 ----
$odclBinary = 0; $odclPlain = 0
foreach ($file in $odclFiles) {
    $bytes = [System.IO.File]::ReadAllBytes($file)
    $head = ''
    if ($bytes.Length -ge 3) { $head = [System.Text.Encoding]::ASCII.GetString($bytes, 0, 3) }
    if ($head -eq 'akz') {
        $odclBinary++
        $reportLines.Add("- ``$file``：二进制 ODCL（akz），运行时可直接加载")
    } else {
        $odclPlain++
        $reportLines.Add("- ``$file``：疑似明文 ODCL v9，当前兼容层不支持，请在 OpenDCL Studio 打开后另存为二进制，或在 FDCL Studio 重建")
    }
}
foreach ($file in $dclFiles) {
    $reportLines.Add("- ``$file``：DCL 文本，原生支持（把所在目录加入支持路径即可 load_dialog）")
}

# ---- 4) 汇总输出 ----
Write-Host ''
Write-Host ("扫描结果：LSP {0} 个 / DCL {1} 个 / ODCL {2} 个（二进制 {3}，疑似明文 {4}）" -f $lspFiles.Count, $dclFiles.Count, $odclFiles.Count, $odclBinary, $odclPlain)
Write-Host ("需要改名的 LSP：{0} 个文件，共 {1} 处；本次{2}" -f $changedFiles, $changedNames, $(if ($Apply) { '已写回（原文件保留 .bak）' } else { '仅预演（加 -Apply 才写回）' }))
if ($unknownNames.Count -gt 0) {
    Write-Host ("未收录的 dcl_/fdcl_ 名字（未修改，请人工确认）：{0}" -f ($unknownNames -join ', '))
}
if ($cancelCloseHits.Count -gt 0) {
    Write-Host ("含 OnCancelClose 的文件（关闭前逻辑需人工迁移）：{0}" -f ($cancelCloseHits -join ', '))
}

if ($Report) {
    $md = New-Object System.Collections.Generic.List[string]
    $md.Add('# OpenDCL → FDCL 迁移报告')
    $md.Add('')
    $md.Add(("生成时间：{0}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')))
    $md.Add('')
    $md.Add('## 汇总')
    $md.Add('')
    $md.Add("- LSP 文件：$($lspFiles.Count) 个")
    $md.Add("- DCL 文件：$($dclFiles.Count) 个")
    $md.Add("- ODCL 文件：$($odclFiles.Count) 个（二进制 $odclBinary，疑似明文 $odclPlain）")
    $md.Add("- 函数名规范化：$changedFiles 个文件，共 $changedNames 处，$(if ($Apply) { '已写回' } else { '仅预演' })")
    $md.Add('')
    $md.Add('## 明细')
    $md.Add('')
    foreach ($l in $reportLines) { $md.Add($l) }
    if ($cancelCloseHits.Count -gt 0) {
        $md.Add('')
        $md.Add('## 需人工确认')
        $md.Add('')
        foreach ($f in $cancelCloseHits) { $md.Add("- ``$f`` 含 OnCancelClose，请按 docs\FDCL-MIGRATION.md 改为关闭前检查/取消逻辑") }
    }
    if ($unknownNames.Count -gt 0) {
        $md.Add('')
        $md.Add('## 未收录的名字')
        $md.Add('')
        foreach ($n in $unknownNames) { $md.Add("- ``$n``") }
    }
    $dir = Split-Path -Parent $Report
    if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    [System.IO.File]::WriteAllLines($Report, $md, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "报告已写入：$Report"
}

