# ============================================================================
#  清洗 OpenDclFunctions.tsv：把「照搬官方帮助原文」的说明列换成自己生成的短说明
#
#  为什么必须清洗：
#    OpenDCL 的帮助文档文本受版权保护（其工程整体还是 GPL），把成段英文原文
#    内嵌进我们的 DLL 属于复制他人文字作品，商业分发有实际风险。
#    函数名、签名、参数名、参数个数属于接口事实，可以保留；解释性文字必须自己写。
#
#  处理内容：
#    1. category        "OpenDCL · 表格"  → "DCL · 表格"（去掉商标名做分类前缀）
#    2. description     官方英文原文      → 由函数名拼出的中性英文说明
#    3. descriptionZh   官方译文/原文     → 由函数名拼出的中文说明（本工具生成）
#    4. description     里残留的 Copyright / 站点名一并清掉
#
#  用法：
#    pwsh sanitize-opendcl-tsv.ps1                 # 默认清洗 src\Core\Data\OpenDclFunctions.tsv
#    pwsh sanitize-opendcl-tsv.ps1 -Path x.tsv     # 指定文件
#    pwsh sanitize-opendcl-tsv.ps1 -WhatIf         # 只统计会改多少行
# ============================================================================
param(
    [string]$Path = "",
    [switch]$WhatIf
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Path)) {
    $Path = Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'src\Core\Data\OpenDclFunctions.tsv'
}
if (-not (Test-Path -LiteralPath $Path)) { throw "找不到资料表：$Path" }

# ---- 与 build-opendcl-tsv.ps1 同一套词表（生成说明用，不涉及任何外部文本）----
$familyZh = @{
    'Project' = '项目'; 'Form' = '表单'; 'Control' = '控件'; 'ComboBox' = '组合框'; 'ImageComboBox' = '图像组合框'
    'ListBox' = '列表框'; 'OptionList' = '选项列表'; 'DwgList' = '图形列表'; 'BlockList' = '块列表'; 'TextBox' = '文本框'
    'Grid' = '表格'; 'Tree' = '树控件'; 'ListView' = '列表视图'; 'Tab' = '页签'; 'TabStrip' = '页签条'; 'ProgressBar' = '进度条'
    'Calendar' = '日历'; 'Month' = '月历'; 'PictureBox' = '图片框'; 'ImageList' = '图像列表'; 'ConfigTab' = '配置页'
    'Animation' = '动画'; 'Animate' = '动画'; 'Html' = '网页框'; 'FileDlg' = '文件对话框'; 'FileExplorer' = '文件浏览'
    'BlockView' = '块预览'; 'SlideView' = '幻灯片'; 'AxControl' = 'ActiveX 控件'; 'AxObject' = 'ActiveX 对象'
    'TextButton' = '文字按钮'; 'GraphicButton' = '图形按钮'; 'CheckBox' = '复选框'; 'OptionButton' = '单选按钮'
    'Slider' = '滑块'; 'NumericBox' = '数值框'; 'Hyperlink' = '超链接'; 'WebBrowser' = '浏览器'; 'DataGrid' = '数据表格'
    'FlushGraphicButtons' = '图形按钮'; 'ActivateEmail' = '邮件'; 'Open' = '通用'
}
$verbZh = @{
    'Show' = '显示'; 'Hide' = '隐藏'; 'Close' = '关闭'; 'CloseAll' = '全部关闭'; 'Open' = '打开'; 'Load' = '载入'; 'Save' = '保存'
    'Get' = '读取'; 'Set' = '设置'; 'Is' = '判断'; 'Add' = '添加'; 'Insert' = '插入'; 'Remove' = '移除'; 'Delete' = '删除'
    'Clear' = '清空'; 'Find' = '查找'; 'Enable' = '启用'; 'Disable' = '禁用'; 'Redraw' = '重绘'; 'Resize' = '调整尺寸'
    'Center' = '居中'; 'Dump' = '导出结构'; 'Import' = '导入'; 'Export' = '导出'; 'Start' = '启动'; 'Stop' = '停止'
    'Play' = '播放'; 'Seek' = '定位'; 'Recalc' = '重算布局'; 'SetFocus' = '设置焦点'; 'SetPos' = '设置位置'
    'SetText' = '设置文字'; 'GetText' = '读取文字'; 'SetValue' = '设置值'; 'GetValue' = '读取值'; 'Invoke' = '调用'
    'Put' = '写入'; 'Release' = '释放'; 'Register' = '注册'; 'Unregister' = '注销'; 'Refresh' = '刷新'; 'Print' = '打印'
    'Select' = '选择'; 'Sort' = '排序'; 'Fill' = '填充'; 'Reset' = '重置'; 'Update' = '更新'; 'Copy' = '复制'; 'Paste' = '粘贴'
}

function FamilyOf([string]$n) {
    $x = $n -replace '^dcl[-_]', '' -replace '_', '-'
    $d = $x.IndexOf('-')
    if ($d -gt 0) { return $x.Substring(0, $d) }
    return $x
}

function ActionOf([string]$n) {
    $x = $n -replace '^dcl[-_]', '' -replace '_', '-'
    $d = $x.IndexOf('-')
    if ($d -gt 0) { return $x.Substring($d + 1) } else { return '' }
}

function VerbZh([string]$action) {
    $a = ($action -split '-')[0]
    if (-not $a) { return '' }
    # 先精确命中（SetText → 设置文字），再退化到前缀（Set → 设置）
    if ($verbZh.ContainsKey($a)) { return $verbZh[$a] }
    foreach ($k in $verbZh.Keys) {
        if ($a.StartsWith($k, [StringComparison]::OrdinalIgnoreCase)) { return $verbZh[$k] }
    }
    return $a
}

function VerbEn([string]$action) {
    $a = ($action -split '-')[0]
    if (-not $a) { return 'Call' }
    return $a
}

# 动作名里的名词（GetRowCount → 读取 + 行 + 数量）
$wordZh = @{
    'Row' = '行'; 'Rows' = '行'; 'Count' = '数量'; 'Text' = '文字'; 'Value' = '值'; 'Values' = '值'
    'Item' = '项'; 'Items' = '项'; 'Index' = '索引'; 'Column' = '列'; 'Columns' = '列'; 'Cell' = '单元格'
    'Width' = '宽'; 'Height' = '高'; 'Color' = '颜色'; 'Font' = '字体'; 'Image' = '图像'; 'Picture' = '图片'
    'List' = '列表'; 'Range' = '范围'; 'Position' = '位置'; 'Size' = '尺寸'; 'Visible' = '可见'
    'Enabled' = '启用'; 'State' = '状态'; 'Data' = '数据'; 'Title' = '标题'; 'Caption' = '标题'
    'Name' = '名称'; 'File' = '文件'; 'Path' = '路径'; 'Zoom' = '缩放'; 'Page' = '页面'; 'Tab' = '页签'
    'Node' = '节点'; 'Nodes' = '节点'; 'Key' = '键'; 'Filter' = '过滤'; 'Alpha' = '透明度'
    'BackColor' = '背景色'; 'ForeColor' = '前景色'; 'Tooltip' = '提示'; 'Style' = '样式'
    'All' = '全部'; 'Current' = '当前'; 'Selected' = '选中'; 'Checked' = '勾选'; 'Extended' = '扩展'
}

function ActionZh([string]$action) {
    $a = ($action -split '-')[0]
    if (-not $a) { return '' }
    $words = [regex]::Matches($a, '([A-Z][a-z0-9]*|[a-z0-9]+)') | ForEach-Object { $_.Value }
    if ($words.Count -eq 0) { return $a }
    $sb = New-Object System.Text.StringBuilder
    foreach ($w in $words) {
        if ($verbZh.ContainsKey($w)) { [void]$sb.Append($verbZh[$w]) }
        elseif ($wordZh.ContainsKey($w)) { [void]$sb.Append($wordZh[$w]) }
        else { [void]$sb.Append($w) }
    }
    return $sb.ToString()
}

# 仅这两种描述是自己写的模板，其余带成段英文一律视为外部原文
$ownTemplate = 'DCL 兼容函数（仅签名与参数个数，说明由本工具生成）'

$lines = Get-Content -LiteralPath $Path
$header = $lines[0]
$out = New-Object System.Collections.Generic.List[string]
$out.Add($header)

$changed = 0
$removedLatin = 0
$brandHits = 0

for ($i = 1; $i -lt $lines.Count; $i++) {
    $line = $lines[$i]
    if (-not $line.Trim()) { continue }
    $c = $line -split "`t"
    if ($c.Count -lt 12) { $out.Add($line); continue }

    $name = $c[0]
    $fam = FamilyOf $name
    $act = ActionOf $name
    $famText = if ($familyZh.ContainsKey($fam)) { $familyZh[$fam] } else { $fam }
    $verbText = ActionZh $act
    $verbEn = VerbEn $act
    $min = $c[4]; $max = $c[5]
    $argText = if ($max -eq '-1') { "参数 ≥$min" } elseif ($min -eq $max) { "参数 $min 个" } else { "参数 $min~$max" }

    $newCat = 'DCL · ' + $famText
    $newDesc = 'DCL compatible function: ' + $verbEn + ' ' + $fam + '.'
    $newDescZh = $famText + ' · ' + $verbText + '（' + $argText + '）'

    if ($c[3] -match 'OpenDCL') { $brandHits++ }
    if ($c[6] -match '[A-Za-z]{3,}\s+[A-Za-z]{3,}\s+[A-Za-z]{3,}') { $removedLatin++ }
    if ($c[3] -ne $newCat -or $c[6] -ne $newDesc -or $c[8] -ne $newDescZh) { $changed++ }

    if ($WhatIf) { $out.Add($line); continue }

    $c[3] = $newCat
    $c[6] = $newDesc
    $c[8] = $newDescZh
    $c[10] = ''
    $c[11] = ''
    $out.Add(($c -join "`t"))
}

if ($WhatIf) {
    Write-Host ("[统计] 共 " + ($lines.Count - 1) + " 行；会被改写的 " + $changed + " 行；含成段英文的行 " + $removedLatin + "；分类里带商标名的行 " + $brandHits)
    return
}

# 备份到仓库外，避免把原始（含官方原文）版本留在工程里
$backup = Join-Path $env:TEMP ('OpenDclFunctions-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.bak.tsv')
Copy-Item -LiteralPath $Path -Destination $backup -Force

$out | Set-Content -LiteralPath $Path -Encoding utf8

# 复核：清洗后不应再出现商标名或成段英文
$after = Get-Content -LiteralPath $Path
$leftBrand = ($after | Select-String 'OpenDCL').Count
$leftLatin = 0
foreach ($l in $after) {
    $c = $l -split "`t"
    if ($c.Count -ge 7 -and $c[6] -match '[A-Za-z]{3,}\s+[A-Za-z]{3,}\s+[A-Za-z]{3,}\s+[A-Za-z]{3,}') { $leftLatin++ }
}

Write-Host ("[完成] 改写 " + $changed + " 行 → " + $Path)
Write-Host ("[复核] 残留商标名 " + $leftBrand + " 处；残留成段英文说明 " + $leftLatin + " 行")
Write-Host ("[备份] 原始文件已移到仓库外：" + $backup)



