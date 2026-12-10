# ============================================================================
#  从 OpenDCL 官方帮助（opendcl.com/HelpFiles/ENU/Reference）生成 IDE 用的
#  dcl-* 函数资料：src\Core\Data\OpenDclFunctions.tsv
#
#  用途：IDE 的补全、调用提示、参数个数检查、拼错时的候选建议都读这份表。
#  说明：只抓「公开帮助文档」的函数参考页（Method / Property），逐条取
#        函数名、语法、返回类型、适用控件与说明，不引用任何源码。
#
#  用法：
#    pwsh build-opendcl-tsv.ps1               # 联网抓取 + 生成
#    pwsh build-opendcl-tsv.ps1 -Offline      # 只用本地缓存重新生成
#    pwsh build-opendcl-tsv.ps1 -Out x.tsv    # 指定输出
# ============================================================================
param(
    [string]$CacheDir = "$env:TEMP\odcl_help",
    [string]$Out = "",
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

if ([string]::IsNullOrWhiteSpace($Out)) {
    $Out = Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'src\Core\Data\OpenDclFunctions.tsv'
}
$pages = Join-Path $CacheDir 'pages'
$base = 'https://opendcl.com/HelpFiles/ENU/Reference'

function Plain([string]$s) {
    if (-not $s) { return '' }
    $s = [regex]::Replace($s, '<[^>]+>', ' ')
    $s = $s -replace '&lt;', '<' -replace '&gt;', '>' -replace '&amp;', '&' -replace '&quot;', '"' -replace '&nbsp;', ' ' -replace '&#39;', "'"
    $s = $s -replace '&rsquo;', "'" -replace '&ldquo;', '"' -replace '&rdquo;', '"' -replace '&copy;', '(c)'
    return ([regex]::Replace($s, '\s+', ' ')).Trim()
}

function Get-Page([string]$url, [string]$dest) {
    if (Test-Path $dest) { return $true }
    for ($i = 1; $i -le 3; $i++) {
        try {
            Invoke-WebRequest -Uri $url -OutFile $dest -TimeoutSec 30 -UseBasicParsing
            return $true
        }
        catch {
            Start-Sleep -Milliseconds 400
        }
    }
    return $false
}

# ---------------------------------------------------------------- 1. 下载
if (-not $Offline) {
    New-Item -ItemType Directory -Force -Path $pages | Out-Null

    $indexes = @(
        @{ Name = 'Method'; Url = "$base/Method/Index.htm" },
        @{ Name = 'Property'; Url = "$base/Property/Index.htm" }
    )

    $jobs = New-Object System.Collections.Generic.List[object]
    foreach ($idx in $indexes) {
        $file = Join-Path $CacheDir ($idx.Name + '_Index.htm')
        if (-not (Get-Page $idx.Url $file)) {
            throw ("索引页下载失败：" + $idx.Url)
        }
        $html = Get-Content $file -Raw
        $links = [regex]::Matches($html, 'href="([^"]+\.htm)"') | ForEach-Object { $_.Groups[1].Value } |
            Where-Object { $_ -notmatch '^\.\.' } | Sort-Object -Unique
        foreach ($l in $links) {
            if ($idx.Name -eq 'Method') {
                $jobs.Add([pscustomobject]@{ Url = "$base/Method/$l"; Rel = 'M_' + ($l -replace '/', '_') })
            }
            elseif ($l -notmatch '/') {
                $jobs.Add([pscustomobject]@{ Url = "$base/Property/$l"; Rel = 'P_' + $l })
            }
        }
    }

    Write-Host ("[信息] 待下载 " + $jobs.Count + " 页（已缓存的跳过）")
    $jobs | ForEach-Object -Parallel {
        $dest = Join-Path $using:pages $_.Rel
        if (Test-Path $dest) { return }
        for ($i = 1; $i -le 3; $i++) {
            try { Invoke-WebRequest -Uri $_.Url -OutFile $dest -TimeoutSec 25 -UseBasicParsing; return }
            catch { Start-Sleep -Milliseconds 400 }
        }
    } -ThrottleLimit 10
}

if (-not (Test-Path $pages)) {
    throw "缓存目录不存在：$pages（去掉 -Offline 先抓一次）"
}

# ---------------------------------------------------------------- 2. 解析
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

$parsed = New-Object System.Collections.Generic.List[object]

# 方法页
foreach ($f in Get-ChildItem $pages -Filter 'M_*.htm' -File) {
    $t = Get-Content $f.FullName -Raw
    $name = Plain ([regex]::Match($t, 'Function Name\s*</th>\s*<td[^>]*>([\s\S]*?)</td>').Groups[1].Value)
    if (-not $name -or $name -notmatch '^dcl-') { continue }
    $m = [regex]::Match($t, '<code id="syntax\d*">([\s\S]*?)</code>')
    $syn = Plain $m.Groups[1].Value
    $ret = Plain ([regex]::Match($t, 'Return Type\s*</th>\s*<td[^>]*>([\s\S]*?)</td>').Groups[1].Value)
    $applies = Plain ([regex]::Match($t, 'Applies To\s*</th>\s*<td[^>]*>([\s\S]*?)</td>').Groups[1].Value)
    $desc = ''
    $j = $t.IndexOf('Applies To')
    if ($j -gt 0) {
        $ps = [regex]::Matches($t.Substring($j), '<p[^>]*>([\s\S]*?)</p>')
        $parts = @()
        foreach ($pp in $ps) {
            $x = Plain $pp.Groups[1].Value
            if ($x.Length -gt 0 -and $x -notmatch '^(Copyright|Ask a Question|Report a Bug)') { $parts += $x }
        }
        if ($parts.Count -gt 0) { $desc = $parts[0] }
    }
    $desc = [regex]::Replace($desc, '\s*Copyright.*$', '')
    if ($desc.Length -gt 400) { $desc = $desc.Substring(0, 400) }
    $parsed.Add([pscustomobject]@{ Name = $name; RawSyntax = $syn; Return = $ret; AppliesTo = $applies; Desc = $desc })
}

# 属性页：getprop / setprop 两条语法（文档里已带对象参数）
foreach ($pf in Get-ChildItem $pages -Filter 'P_*.htm' -File) {
    $pt = Get-Content $pf.FullName -Raw
    $ptype = Plain ([regex]::Match($pt, 'Type\s*</th>\s*<td[^>]*>([\s\S]*?)</td>').Groups[1].Value)
    $papplies = Plain ([regex]::Match($pt, 'Applies To\s*</th>\s*<td[^>]*>([\s\S]*?)</td>').Groups[1].Value)
    $pdesc = ''
    $pps = [regex]::Matches($pt, '<p[^>]*>([\s\S]*?)</p>')
    foreach ($pp in $pps) {
        $x = Plain $pp.Groups[1].Value
        if ($x.Length -gt 0 -and $x -notmatch '^(Copyright|Ask a Question)') { $pdesc = $x; break }
    }
    $pdesc = [regex]::Replace($pdesc, '\s*Copyright.*$', '')
    if ($pdesc.Length -gt 400) { $pdesc = $pdesc.Substring(0, 400) }
    foreach ($id in @('getprop', 'setprop')) {
        $pm = [regex]::Match($pt, '<code id="' + $id + '">([\s\S]*?)</code>')
        $psyn = Plain $pm.Groups[1].Value
        if (-not $psyn) { continue }
        $pnm = (($psyn.Trim().TrimStart('(')) -split '[\s)]')[0]
        if ($pnm -notmatch '^dcl-') { continue }
        $pret = if ($id -eq 'setprop') { 'Boolean' } else { ($ptype -split '[ (]')[0] }
        if (-not $pret) { $pret = 'Value' }
        $parsed.Add([pscustomobject]@{ Name = $pnm; RawSyntax = $psyn; Return = $pret; AppliesTo = $papplies; Desc = $pdesc })
    }
}

Write-Host ("[信息] 文档页解析：" + $parsed.Count + " 条函数记录")

# ---------------------------------------------------------------- 3. 语法 → 签名 + 参数个数
function ParseSyntax([string]$raw) {
    if (-not $raw) { return $null }
    $s = $raw.Trim()
    if ($s.StartsWith('(')) { $s = $s.Substring(1) }
    if ($s.EndsWith(')')) { $s = $s.Substring(0, $s.Length - 1) }

    # 参数本身是列表的复杂签名（如 DrawArc 的 List of Lists）：不拆参、不校验个数
    if ($s.IndexOf('(') -ge 0) {
        $flat = [regex]::Replace($raw.Trim(), '\s+', ' ')
        if ($flat.Length -gt 160) { $flat = $flat.Substring(0, 157) + '...' }
        return [pscustomobject]@{ Signature = $flat; Min = 1; Max = -1; ReqNames = @('<object>'); OptNames = @() }
    }

    $s = [regex]::Replace($s, '\[\s*as\s+[^\]]*\]', ' ')

    $opt = New-Object System.Collections.Generic.List[string]
    $sb = New-Object System.Text.StringBuilder
    $i = 0
    while ($i -lt $s.Length) {
        if ($s[$i] -eq '{') {
            $d = 1; $i++; $g = ''
            while ($i -lt $s.Length -and $d -gt 0) {
                if ($s[$i] -eq '{') { $d++ }
                elseif ($s[$i] -eq '}') { $d--; if ($d -eq 0) { $i++; break } }
                if ($d -gt 0) { $g += $s[$i] }
                $i++
            }
            $opt.Add(([regex]::Replace($g, '\s+', ' ')).Trim())
            [void]$sb.Append(' @OPTSLOT ')
            continue
        }
        [void]$sb.Append($s[$i]); $i++
    }

    $tokens = @(([regex]::Replace($sb.ToString(), '\s+', ' ')).Trim() -split ' ' | Where-Object { $_ -ne '' })
    if ($tokens.Count -eq 0) { return $null }
    $funcToken = $tokens[0]

    $req = New-Object System.Collections.Generic.List[string]
    $parts = @()
    $optIdx = 0
    for ($k = 1; $k -lt $tokens.Count; $k++) {
        $tk = $tokens[$k]
        if ($tk -eq '@OPTSLOT') {
            $nm = ''
            if ($optIdx -lt $opt.Count) { $nm = $opt[$optIdx] }
            $optIdx++
            if (-not $nm) { $nm = 'Arg' + $optIdx }
            $nm = ([regex]::Replace($nm, '\s+', '')).Trim()
            $parts += ('[' + $nm + ']')
            continue
        }
        if ($tk -match '^<(.+)>$') {
            $nm = '<' + $matches[1].ToLowerInvariant() + '>'
            $parts += $nm; $req.Add($nm); continue
        }
        $tk = $tk.Trim('[', ']', ' ')
        if ($tk.Length -eq 0) { continue }
        $parts += $tk; $req.Add($tk)
    }

    $inner = ($parts -join ' ')
    if ($inner.Length -gt 0) { $sig = '(' + $funcToken + ' ' + $inner + ')' } else { $sig = '(' + $funcToken + ')' }
    return [pscustomobject]@{ Signature = $sig; Min = $req.Count; Max = $req.Count + $opt.Count; ReqNames = $req; OptNames = $opt }
}

function FamilyOf([string]$n) {
    $x = $n -replace '^dcl-', ''
    $d = $x.IndexOf('-')
    if ($d -gt 0) { return $x.Substring(0, $d) }
    return $x
}
function ActionOf([string]$n) {
    $x = $n -replace '^dcl-', ''
    $d = $x.IndexOf('-')
    if ($d -gt 0) { return $x.Substring($d + 1) } else { return '' }
}
function VerbOf([string]$action) {
    $a = ($action -split '-')[0]
    foreach ($k in $verbZh.Keys) {
        if ($a.StartsWith($k, [StringComparison]::OrdinalIgnoreCase)) { return $verbZh[$k] }
    }
    return $a
}
function EscTsv([string]$s) {
    if ($null -eq $s) { return '' }
    return ($s -replace "`t", ' ' -replace "`r", ' ' -replace "`n", ' ')
}

$byName = @{}
foreach ($p in $parsed) { if (-not $byName.ContainsKey($p.Name)) { $byName[$p.Name] = $p } }

$ordered = New-Object System.Collections.Generic.List[string]

# 先并入兼容层的 530 个官方函数名清单（文档页可能没单列个别函数）
$namesFile = Join-Path (Split-Path $PSScriptRoot -Parent) 'opendcl-functions.tsv'
if (Test-Path $namesFile) {
    foreach ($line in Get-Content $namesFile) {
        if (-not $line.Trim()) { continue }
        $n = 'dcl-' + (($line -split "`t")[0].Trim())
        if (-not $ordered.Contains($n)) { $ordered.Add($n) }
    }
}

foreach ($p in $parsed) { if (-not $ordered.Contains($p.Name)) { $ordered.Add($p.Name) } }
$ordered.Sort([StringComparer]::OrdinalIgnoreCase)

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("name`tsignature`treturnType`tcategory`tminArgs`tmaxArgs`tdescription`tparameters`tdescriptionZh`tparametersZh`texample`treturnZh")

foreach ($n in $ordered) {
    $fam = FamilyOf $n
    $act = ActionOf $n
    $p = $byName[$n]
    $sigInfo = $null
    if ($p) { $sigInfo = ParseSyntax $p.RawSyntax }

    if ($sigInfo -and $sigInfo.Signature) {
        $sig = $sigInfo.Signature
        $min = $sigInfo.Min; $max = $sigInfo.Max
        $paramEn = @()
        foreach ($r in $sigInfo.ReqNames) { $paramEn += ($r + ': Value') }
        foreach ($o in $sigInfo.OptNames) { $paramEn += ($o + ': Value (optional)') }
        $retType = ($p.Return -split '[ (]')[0]
        if (-not $retType) { $retType = 'Value' }
        $desc = $p.Desc
        $descZh = (($familyZh[$fam]) ? $familyZh[$fam] : $fam) + '：' + (VerbOf $act)
        if ($p.AppliesTo) { $descZh += '（适用于 ' + $p.AppliesTo + '）' }
        $paramsZhText = (($sigInfo.ReqNames | ForEach-Object { $_.Trim('<', '>') }) + ($sigInfo.OptNames | ForEach-Object { $_ + '（可选）' })) -join '、'
        $cat = 'DCL · ' + (($familyZh[$fam]) ? $familyZh[$fam] : $fam)
    }
    else {
        # 官方页未单列：保留名字，签名按「对象 + 任意可选」生成，不参与参数个数校验
        $sig = "($n <object> ...)"
        $min = 1; $max = -1
        $retType = 'Value'
        $desc = 'OpenDCL 兼容函数（官方参考未单列页面，参数个数不作校验）。'
        $paramEn = 'object: Control | ...: 其它参数'
        $descZh = (($familyZh[$fam]) ? $familyZh[$fam] : $fam) + '：' + (VerbOf $act) + '（参数按兼容层原样传递）'
        $paramsZhText = '对象、其余参数'
        $cat = 'DCL · ' + (($familyZh[$fam]) ? $familyZh[$fam] : $fam)
    }

    $row = @($n, $sig, $retType, $cat, $min, $max, (EscTsv $desc), (EscTsv $paramEn), (EscTsv $descZh), (EscTsv $paramsZhText), '', '')
    $lines.Add(($row -join "`t"))

    $alias = $n -replace '^dcl-', 'dcl_' -replace '-', '_'
    $row2 = @($alias, $sig, $retType, $cat, $min, $max, (EscTsv $desc), (EscTsv $paramEn), (EscTsv $descZh), (EscTsv $paramsZhText), '', '')
    $lines.Add(($row2 -join "`t"))
}

$dir = Split-Path $Out -Parent
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
$lines | Set-Content $Out -Encoding utf8

# 关键合规步骤：帮助文档正文受版权保护，禁止随产物分发。
# 抓取阶段只保留「函数名 / 签名 / 返回类型 / 参数名 / 参数个数」这些接口事实，
# 说明列一律交给清洗脚本用函数名重新生成。
$sanitizer = Join-Path $PSScriptRoot 'sanitize-opendcl-tsv.ps1'
if (Test-Path $sanitizer) { & $sanitizer -Path $Out }

$withSig = ($ordered | Where-Object { $byName[$_] }).Count
Write-Host ("[完成] " + $ordered.Count + " 个函数（" + $withSig + " 个有官方签名），写出 " + ($lines.Count - 1) + " 行 → " + $Out)
Write-Host "[提示] 生成后重新编译 IDE：dotnet build FreePressIDE.csproj -c Release"
