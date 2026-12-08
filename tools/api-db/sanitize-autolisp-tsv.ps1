# ============================================================================
#  清洗 AutoLispFunctions.tsv：压掉搬运来的帮助正文与示例，只留简短摘要
#
#  背景：
#    这张函数表里 3000 多条记录的函数名、签名、参数名是接口事实，可以保留；
#    但说明列和示例列里混进了成段的中文/英文参考文档正文（部分原文里还带着
#    「明经通道」这类第三方站点字样），示例列基本是照抄的命令行实录。
#    成段正文和示例属于他人文字作品，不能随 DLL 分发。
#
#  处理：
#    1. descriptionZh / description / parametersZh / parameters
#       超过上限就截到第一个句号（或上限处），加省略号；
#    2. example 整列清空（示例最容易被指认，且对补全/诊断没有作用）；
#    3. 文本里出现的「明经通道」等第三方站点名替换为中性词。
#
#  用法：
#    pwsh sanitize-autolisp-tsv.ps1            # 处理 src 与 FreeDebugger 两份
#    pwsh sanitize-autolisp-tsv.ps1 -WhatIf    # 只统计
# ============================================================================
param(
    [string[]]$Path = @(),
    [int]$DescZhLimit = 80,
    [int]$DescLimit = 100,
    [int]$ParamLimit = 100,
    [switch]$WhatIf
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent

if ($Path.Count -eq 0) {
    $Path = @(
        (Join-Path $repo 'src\Core\Data\AutoLispFunctions.tsv'),
        (Join-Path $repo 'FreeDebugger\src\Core\Data\AutoLispFunctions.tsv')
    )
}

# 第三方站点/作者署名痕迹（出现在正文里说明该行是搬运来的）
$brandFix = @{
    '明经通道' = 'AutoLISP'
}

function Cut([string]$s, [int]$limit) {
    if (-not $s) { return $s }
    if ($s.Length -le $limit) { return $s }
    $head = $s.Substring(0, $limit)
    $cut = -1
    foreach ($ch in @('。', '；', '！', '？', '. ', '; ')) {
        $cut = [Math]::Max($cut, $head.LastIndexOf($ch))
    }
    if ($cut -ge 20) { return $s.Substring(0, $cut + 1).TrimEnd() }
    return $head.TrimEnd() + '…'
}

foreach ($p in $Path) {
    if (-not (Test-Path -LiteralPath $p)) { Write-Host "[跳过] 不存在：$p"; continue }

    $lines = Get-Content -LiteralPath $p
    $out = New-Object System.Collections.Generic.List[string]
    $out.Add($lines[0])

    $brandRows = 0; $cutRows = 0; $exRows = 0

    for ($i = 1; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if (-not $line.Trim()) { continue }
        $c = $line -split "`t"
        if ($c.Count -lt 12) { $out.Add($line); continue }

        $orig = $line
        foreach ($k in $brandFix.Keys) {
            if ($c -match [regex]::Escape($k)) {
                for ($j = 0; $j -lt $c.Count; $j++) { $c[$j] = $c[$j].Replace($k, $brandFix[$k]) }
                $brandRows++
            }
        }

        $c[6] = Cut $c[6] $DescLimit
        $c[7] = Cut $c[7] $ParamLimit
        $c[8] = Cut $c[8] $DescZhLimit
        $c[9] = Cut $c[9] $ParamLimit
        if ($c[10]) { $exRows++ }
        $c[10] = ''

        $new = $c -join "`t"
        if ($new -ne $orig) { $cutRows++ }
        $out.Add($new)
    }

    $name = Split-Path $p -Leaf
    if ($WhatIf) {
        Write-Host ("[统计] $p：$($lines.Count - 1) 行；需改写 $cutRows 行；清示例 $exRows 行；含第三方站点名 $brandRows 行")
        continue
    }

    $backup = Join-Path $env:TEMP ('AutoLispFunctions-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $name + '.bak')
    Copy-Item -LiteralPath $p -Destination $backup -Force
    $out | Set-Content -LiteralPath $p -Encoding utf8
    Write-Host ("[完成] $name：改写 $cutRows 行，清示例 $exRows 行，站点名 $brandRows 行 → $p")
    Write-Host ("[备份] $backup")
}
