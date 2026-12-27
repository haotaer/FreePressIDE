<#
  生成 IDE 内置 FDCL 函数表 src\Core\Data\FdclFunctions.tsv。

  数据来源（按优先级）：
    1. docs\FDCL-CAD-API.md 与 docs\FDCL-UI-API.md 的函数表（人工维护的签名 + 中文说明）；
    2. FreeFdclRuntime 源码里 [LispFunction("fdcl...")] 方法上方的 XML 注释
       （要求注释以 (fdcl:xxx ...) 签名开头，例如 /// <summary>(fdcl:cad-info) → ...</summary>）；
    3. 本脚本内置的补充表（FdclLispApi 里没有注释的 control-/combo-/list-/grid-/form-/error 系列）。

  用法：pwsh -File tools\gen-fdcl-functions.ps1
#>
param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
Set-Location $RepoRoot

$header = "name`tsignature`treturnType`tcategory`tminArgs`tmaxArgs`tdescription`tparameters`tdescriptionZh`tparametersZh`texample`treturnZh"

function Compute-Arity([string]$signature) {
    if (-not $signature) { return @(-1, -1) }
    $open = $signature.IndexOf('(')
    $close = $signature.LastIndexOf(')')
    if ($open -lt 0 -or $close -le $open) { return @(-1, -1) }
    $body = $signature.Substring($open + 1, $close - $open - 1)
    # 折叠示例字面量：文档里的签名常直接写 '"a b"' 或 '(("a" "b") ("c" "d"))'，它们各只是一个参数。
    $sb = New-Object System.Text.StringBuilder
    for ($q = 0; $q -lt $body.Length; $q++) {
        $ch = $body[$q]
        if ($ch -eq "'" -and $q + 1 -lt $body.Length -and $body[$q + 1] -eq '(') {
            $d = 0; $r = $q + 1
            for (; $r -lt $body.Length; $r++) {
                if ($body[$r] -eq '(') { $d++ }
                elseif ($body[$r] -eq ')') { $d--; if ($d -eq 0) { break } }
            }
            [void]$sb.Append("'x"); $q = $r; continue
        }
        if ($ch -eq '"') {
            $r = $q + 1
            while ($r -lt $body.Length -and $body[$r] -ne '"') { $r++ }
            [void]$sb.Append('"x"'); $q = $r; continue
        }
        [void]$sb.Append($ch)
    }
    $body = $sb.ToString()
    $i = 0
    while ($i -lt $body.Length -and [char]::IsWhiteSpace($body[$i])) { $i++ }
    while ($i -lt $body.Length -and -not [char]::IsWhiteSpace($body[$i]) -and $body[$i] -ne '[' -and $body[$i] -ne ']') { $i++ }
    $optional = $false; $unlimited = $false; $required = 0; $optCount = 0; $depth = 0
    while ($i -lt $body.Length) {
        $c = $body[$i]
        if ($c -eq '[') { $depth++; $optional = $true; $i++; continue }
        if ($c -eq ']') { $depth--; if ($depth -le 0) { $depth = 0; $optional = $false }; $i++; continue }
        if ([char]::IsWhiteSpace($c)) { $i++; continue }
        if ($c -eq '.') {
            $j = $i; $dots = 0
            while ($j -lt $body.Length -and $body[$j] -eq '.') { $dots++; $j++ }
            if ($dots -ge 2) { $unlimited = $true; $i = $j; continue }
        }
        if ($c -eq '/' -or $c -eq '|') { $i++; continue }
        $start = $i
        while ($i -lt $body.Length -and -not [char]::IsWhiteSpace($body[$i]) -and $body[$i] -ne '[' -and $body[$i] -ne ']') { $i++ }
        $token = $body.Substring($start, $i - $start).Trim()
        if ($token.Length -eq 0) { continue }
        if ($token.EndsWith('...')) { $unlimited = $true; if (-not $optional) { $required++ } else { $optCount++ }; continue }
        if ($unlimited) { continue }
        if ($optional) { $optCount++ } else { $required++ }
    }
    return @($required, $(if ($unlimited) { -1 } else { $required + $optCount }))
}

function Clean-Text([string]$s) {
    if (-not $s) { return '' }
    $t = $s -replace '///', '' -replace '</?summary>', '' -replace '<para>', '' -replace '</para>', ''
    $t = $t -replace '\s+', ' '
    return $t.Trim()
}

# ---- 1) 文档函数表 ----
$docRows = @{}
foreach ($md in @('docs\FDCL-CAD-API.md', 'docs\FDCL-UI-API.md')) {
    if (-not (Test-Path $md)) { continue }
    $isCad = $md -like '*CAD*'
    $category = if ($isCad) { 'FDCL · CAD' } else { 'FDCL · UI' }
    foreach ($line in Get-Content $md -Encoding UTF8) {
        $t = $line.Trim()
        if (-not $t.StartsWith('|')) { continue }
        $cells = $t.Trim('|').Split('|')
        if ($cells.Count -lt 2) { continue }
        $sigCell = $cells[0].Trim()
        if ($sigCell -notmatch '`\(fdcl') { continue }
        $docCell = ($cells[1..($cells.Count - 1)] -join '|').Trim()
        $docCell = $docCell.Replace('\|', '|').Trim()
        # 单元格里可能有多个签名：`(fdcl:ui-wait "处理中…")` / `(fdcl:ui-wait-end)`
        # 每个签名按括号配平截取（签名里允许嵌套括号，如 ui-spec 的 '((类型 键 ...) ...)）
        for ($pos = 0; $pos -lt $sigCell.Length; ) {
            $s0 = $sigCell.IndexOf('(fdcl', $pos, [System.StringComparison]::Ordinal)
            if ($s0 -lt 0) { break }
            $dep = 0; $e0 = -1
            for ($k = $s0; $k -lt $sigCell.Length; $k++) {
                if ($sigCell[$k] -eq '(') { $dep++ }
                elseif ($sigCell[$k] -eq ')') { $dep--; if ($dep -eq 0) { $e0 = $k; break } }
            }
            if ($e0 -lt 0) { break }
            $sig = $sigCell.Substring($s0, $e0 - $s0 + 1).Trim()
            $pos = $e0 + 1
            $name = (($sig -replace '^\s*\(', '') -split '\s+' | Select-Object -First 1).TrimEnd(')')
            if (-not $name) { continue }
            if (-not $docRows.ContainsKey($name)) {
                $docRows[$name] = @{ Signature = $sig; Zh = $docCell; Category = $category }
            }
        }
    }
}

# ---- 2) 源码 XML 注释 ----
$srcRows = @{}
$csFiles = Get-ChildItem 'FreeFdclRuntime\src' -Recurse -Include *.cs | Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' }
foreach ($f in $csFiles) {
    $lines = Get-Content $f.FullName -Encoding UTF8
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $m = [regex]::Match($lines[$i], '\[LispFunction\("(fdcl[:\-][^"]+)"')
        if (-not $m.Success) { continue }
        $name = $m.Groups[1].Value
        $j = $i - 1; $docParts = @()
        while ($j -ge 0 -and ($lines[$j].Trim().StartsWith('///') -or $lines[$j].Trim().StartsWith('[') -or $lines[$j].Trim() -eq '')) {
            if ($lines[$j].Trim().StartsWith('///')) { $docParts = @($lines[$j].Trim()) + $docParts }
            $j--
        }
        if ($docParts.Count -eq 0) { continue }
        $doc = Clean-Text ($docParts -join ' ')
        # 取第一个平衡括号里的签名
        $start = $doc.IndexOf('(fdcl')
        if ($start -lt 0) { continue }
        $depth = 0; $end = -1
        for ($k = $start; $k -lt $doc.Length; $k++) {
            if ($doc[$k] -eq '(') { $depth++ }
            elseif ($doc[$k] -eq ')') { $depth--; if ($depth -eq 0) { $end = $k; break } }
        }
        if ($end -lt 0) { continue }
        $sig = $doc.Substring($start, $end - $start + 1).Trim()
        $rest = $doc.Substring($end + 1).Trim().TrimStart('→', '-', '—').Trim()
        if ($rest.Length -gt 140) { $rest = $rest.Substring(0, 140).TrimEnd() + '…' }
        if (-not $srcRows.ContainsKey($name)) {
            $srcRows[$name] = @{ Signature = $sig; Zh = $rest }
        }
    }
}

# ---- 3) 内置补充表（无注释的 FdclLispApi 函数）----
$curatedText = @'
fdcl:report-error|(fdcl:report-error "处理函数" "消息" [表单])|1|3|FDCL · 错误处理|记录一次回调错误并在连续失败时自动停用处理函数，返回是否仍启用|Report a callback error and auto-disable the handler after repeated failures.
fdcl:callback-enabled|(fdcl:callback-enabled "处理函数")|1|1|FDCL · 错误处理|查询回调处理函数是否仍处于启用状态|Check whether a callback handler is still enabled.
fdcl:note-callback-ok|(fdcl:note-callback-ok "处理函数")|1|1|FDCL · 错误处理|记一次成功调用（重置连续失败计数）|Record a successful callback call.
fdcl:last-error|(fdcl:last-error)|0|0|FDCL · 错误处理|最近一条回调错误描述；无则 nil|Last recorded callback error, or nil.
fdcl:error-count|(fdcl:error-count ["处理函数"])|0|1|FDCL · 错误处理|错误次数统计（可指定处理函数）|Number of recorded errors.
fdcl:error-report|(fdcl:error-report)|0|0|FDCL · 错误处理|全部回调错误汇总文本|Summary text of all callback errors.
fdcl:clear-errors|(fdcl:clear-errors)|0|0|FDCL · 错误处理|清空回调错误记录|Clear recorded callback errors.
fdcl:compat-info|(fdcl:compat-info)|0|0|FDCL · 诊断|兼容层自检信息：当前错误显示设置、运行时版本等|FDCL compatibility self-check info.
fdcl:project-load|(fdcl:project-load "路径" [项目键] [重载=T])|1|3|FDCL · 项目|加载 .fdcl/.odcl 项目，返回项目键；失败返回 nil|Load an FDCL/ODCL project file.
fdcl:embed-load|(fdcl:embed-load 数据 [项目键] [表单名] [密码])|1|4|FDCL · 项目|从内嵌 base64 项目数据加载项目/表单|Load project/form from embedded base64 data.
fdcl:project-symbols|(fdcl:project-symbols "项目键")|1|1|FDCL · 项目|项目里定义的 LISP 符号列表|List LISP symbols defined in a project.
fdcl:project-unload|(fdcl:project-unload "项目键")|1|1|FDCL · 项目|卸载项目，返回 T / nil|Unload a project.
fdcl:project-list|(fdcl:project-list)|0|0|FDCL · 项目|已加载项目列表（每行 "键/路径/..."）|List loaded projects.
fdcl:form-show|(fdcl:form-show "路径")|1|1|FDCL · 表单|按项目文件路径显示表单，返回表单句柄或 nil|Show a form by project path.
fdcl:form-close|(fdcl:form-close "路径" ["原因"])|1|2|FDCL · 表单|关闭指定表单，原因透传给 #close 回调|Close a form.
fdcl:form-hide|(fdcl:form-hide "路径")|1|1|FDCL · 表单|隐藏表单（保留控件状态）|Hide a form.
fdcl:form-active|(fdcl:form-active "路径")|1|1|FDCL · 表单|表单是否仍存活（T / nil）|Whether a form is still alive.
fdcl:form-title|(fdcl:form-title "路径" ["新标题"])|1|2|FDCL · 表单|读取或设置表单窗口标题|Get or set a form title.
fdcl:form-list|(fdcl:form-list)|0|0|FDCL · 表单|已打开表单列表（每行 "路径/是否存活"）|List open forms.
fdcl:control-getvalue|(fdcl:control-getvalue "表单/控件")|1|1|FDCL · 控件|读控件值|Get control value.
fdcl:control-setvalue|(fdcl:control-setvalue "表单/控件" 值)|1|2|FDCL · 控件|写控件值并返回写入后的值|Set control value.
fdcl:control-gettext|(fdcl:control-gettext "表单/控件")|1|1|FDCL · 控件|读控件文本|Get control text.
fdcl:control-settext|(fdcl:control-settext "表单/控件" "文本")|1|2|FDCL · 控件|写控件文本|Set control text.
fdcl:control-backcolor|(fdcl:control-backcolor "表单/控件" "颜色")|1|2|FDCL · 控件|设置控件背景色|Set control background color.
fdcl:control-enable|(fdcl:control-enable "表单/控件" [T/nil])|1|2|FDCL · 控件|启用/禁用控件|Enable or disable a control.
fdcl:control-visible|(fdcl:control-visible "表单/控件" [T/nil])|1|2|FDCL · 控件|显示/隐藏控件|Show or hide a control.
fdcl:control-focus|(fdcl:control-focus "表单/控件")|1|1|FDCL · 控件|把输入焦点移到控件|Focus a control.
fdcl:control-enabled-p|(fdcl:control-enabled-p "表单/控件")|1|1|FDCL · 控件|控件是否启用|Whether a control is enabled.
fdcl:control-visible-p|(fdcl:control-visible-p "表单/控件")|1|1|FDCL · 控件|控件是否可见|Whether a control is visible.
fdcl:control-exists-p|(fdcl:control-exists-p "表单/控件")|1|1|FDCL · 控件|控件是否存在|Whether a control exists.
fdcl:combo-addstring|(fdcl:combo-addstring "表单/控件" "文本")|1|2|FDCL · 控件|向 ComboBox 末尾追加一项，返回索引|Append an item to a ComboBox.
fdcl:combo-insertstring|(fdcl:combo-insertstring "表单/控件" "文本" [索引])|1|3|FDCL · 控件|在指定位置插入一项，返回索引|Insert an item into a ComboBox.
fdcl:combo-clear|(fdcl:combo-clear "表单/控件")|1|1|FDCL · 控件|清空 ComboBox 选项|Clear ComboBox items.
fdcl:combo-findstring|(fdcl:combo-findstring "表单/控件" "文本")|1|2|FDCL · 控件|查找 ComboBox 项索引（不区分大小写），找不到返回 -1|Find an item index in a ComboBox.
fdcl:combo-getcursel|(fdcl:combo-getcursel "表单/控件")|1|1|FDCL · 控件|读 ComboBox 当前选中索引|Get selected index of a ComboBox.
fdcl:combo-setcursel|(fdcl:combo-setcursel "表单/控件" 索引)|1|2|FDCL · 控件|设置 ComboBox 当前选中索引|Set selected index of a ComboBox.
fdcl:combo-getebtext|(fdcl:combo-getebtext "表单/控件")|1|1|FDCL · 控件|读 ComboBox 编辑框文本|Get the edit-box text of a ComboBox.
fdcl:list-add|(fdcl:list-add "表单/控件" '("A" "B"))|1|2|FDCL · 控件|批量向 ListBox 添加选项|Add items to a ListBox.
fdcl:list-addstring|(fdcl:list-addstring "表单/控件" "文本")|1|2|FDCL · 控件|向 ListBox 追加一项，返回索引|Append an item to a ListBox.
fdcl:list-clear|(fdcl:list-clear "表单/控件")|1|1|FDCL · 控件|清空 ListBox|Clear a ListBox.
fdcl:list-setcursel|(fdcl:list-setcursel "表单/控件" 索引)|1|2|FDCL · 控件|设置 ListBox 选中索引|Set selected index of a ListBox.
fdcl:list-getcursel|(fdcl:list-getcursel "表单/控件")|1|1|FDCL · 控件|读 ListBox 选中索引|Get selected index of a ListBox.
fdcl:list-getcount|(fdcl:list-getcount "表单/控件")|1|1|FDCL · 控件|ListBox 选项个数|Item count of a ListBox.
fdcl:list-deletestring|(fdcl:list-deletestring "表单/控件" 索引)|1|2|FDCL · 控件|删除 ListBox 指定项|Delete an item from a ListBox.
fdcl:grid-addrow|(fdcl:grid-addrow "表单/控件" [行数])|1|2|FDCL · 控件|向表格追加空行，返回最后一行索引|Append rows to a grid.
fdcl:grid-clear|(fdcl:grid-clear "表单/控件")|1|1|FDCL · 控件|清空表格|Clear a grid.
fdcl:grid-rowcount|(fdcl:grid-rowcount "表单/控件")|1|1|FDCL · 控件|表格行数|Row count of a grid.
fdcl:grid-getcell|(fdcl:grid-getcell "表单/控件" 行 列)|1|3|FDCL · 控件|读单元格文本|Get a grid cell text.
fdcl:grid-setcell|(fdcl:grid-setcell "表单/控件" 行 列 "值")|1|4|FDCL · 控件|写单元格文本|Set a grid cell text.
fdcl:grid-getcheck|(fdcl:grid-getcheck "表单/控件" 行 列)|1|3|FDCL · 控件|读勾选单元格状态|Get a grid check-box cell state.
fdcl:grid-setcheck|(fdcl:grid-setcheck "表单/控件" 行 列 T/nil)|1|4|FDCL · 控件|写勾选单元格状态|Set a grid check-box cell state.
fdcl:grid-setstyle|(fdcl:grid-setstyle ...)|0|-1|FDCL · 控件|预留：单元格样式（老代码调用不报错，直接返回 T）|Reserved grid style hook.
fdcl:info|(fdcl:info)|0|0|FDCL · 诊断|运行时版本与构建信息|Runtime version/build info.
fdcl:selftest|(fdcl:selftest)|0|0|FDCL · 诊断|运行内置自检并返回报告文本|Run the built-in self test.
fdcl:probe|(fdcl:probe ...)|0|-1|FDCL · 诊断|回显各参数类型（调试用）|Echo argument types (debug).
fdcl:log|(fdcl:log "文本")|1|1|FDCL · 诊断|写入 FDCL 会话日志|Append to the FDCL session log.
fdcl:dcl|(fdcl:dcl "动作" ...)|0|-1|FDCL · 兼容层|dcl-* 垫片的统一分派入口（内部用，LISP 侧请调用 dcl-*）|Dispatcher used by the dcl-* shim.
fdcl:ui-key|(fdcl:ui-key 表单 "键" "目标" ["键" "目标" ...])|3|-1|FDCL · UI|键位映射到按钮（可多组键/按钮对）|Map keys to buttons of a form.
fdcl-Form-BindKey|(fdcl-Form-BindKey "项目/表单" "键" "目标" ["键" "目标" ...])|3|-1|FDCL · 表单|给已打开的表单追加键位：任意键盘键 / ctrl+组合 / 鼠标键|Bind extra keys on an open form.
fdcl:form-bindkey|(fdcl:form-bindkey "项目/表单" "键" "目标" ["键" "目标" ...])|3|-1|FDCL · 表单|同 fdcl-Form-BindKey：给表单追加键位绑定|Bind extra keys on an open form.
fdcl:cad-find|(fdcl:cad-find ["type=类型"] ["layer=模式"] ["text=内容"] ["color=号"] ...)|0|-1|FDCL · CAD|按条件过滤查找实体，返回句柄列表|Find entities by filters and return handle list.
fdcl:cad-xdata-set|(fdcl:cad-xdata-set 句柄 "APPNAME" 值1 [值2 ...])|2|-1|FDCL · CAD|写扩展数据（XData），返回 T / nil|Write XData on an entity.
'@

$curated = @{}
foreach ($line in ($curatedText -split "`r?`n")) {
    if (-not $line.Trim()) { continue }
    $p = $line.Split('|')
    if ($p.Count -lt 7) { continue }
    $curated[$p[0]] = @{ Signature = $p[1]; Min = [int]$p[2]; Max = [int]$p[3]; Category = $p[4]; Zh = $p[5]; En = $p[6] }
}

# ---- 4) 合并 ----
$allNames = New-Object System.Collections.Generic.List[string]
$seen = @{}
foreach ($dict in @($curated, $docRows, $srcRows)) {
    foreach ($k in $dict.Keys) { if (-not $seen.ContainsKey($k)) { $seen[$k] = $true; $allNames.Add($k) } }
}
$allNames.Sort([System.StringComparer]::OrdinalIgnoreCase)

function Esc([string]$s) { if ($null -eq $s) { return '' }; return ($s -replace "`t", ' ' -replace "`r", ' ' -replace "`n", ' ') }

$out = New-Object System.Collections.Generic.List[string]
$out.Add($header)
$stats = @{ curated = 0; doc = 0; src = 0 }
foreach ($name in $allNames) {
    $sig = ''; $zh = ''; $en = ''; $cat = ''; $min = -1; $max = -1
    if ($curated.ContainsKey($name)) {
        $c = $curated[$name]
        $sig = $c.Signature; $zh = $c.Zh; $en = $c.En; $cat = $c.Category; $min = $c.Min; $max = $c.Max
        $stats.curated++
    }
    if ($docRows.ContainsKey($name)) {
        $d = $docRows[$name]
        if (-not $sig) { $sig = $d.Signature; $zh = $d.Zh; $cat = $d.Category; $stats.doc++ }
        elseif (-not $zh) { $zh = $d.Zh }
    }
    if ($srcRows.ContainsKey($name) -and -not $sig) {
        $s = $srcRows[$name]
        $sig = $s.Signature; $zh = $s.Zh; $cat = if ($name -like 'fdcl:cad-*') { 'FDCL · CAD' } elseif ($name -like 'fdcl:ui-*') { 'FDCL · UI' } else { 'FDCL · 其他' }
        $stats.src++
    }
    if (-not $sig) { $sig = "($name)" }
    if (-not $cat) { $cat = 'FDCL · 其他' }
    if (-not $en) { $en = if ($zh) { "FDCL built-in — $zh" } else { "FDCL built-in function $name" } }
    if ($min -lt 0 -and $max -lt 0) {
        $a = Compute-Arity $sig
        $min = $a[0]; $max = $a[1]
    }
    $out.Add((@($name, $sig, 'Value', $cat, $min, $max, (Esc $en), '', (Esc $zh), '', '', '') -join "`t"))
}

$target = 'src\Core\Data\FdclFunctions.tsv'
[System.IO.File]::WriteAllLines((Join-Path $RepoRoot $target), $out, (New-Object System.Text.UTF8Encoding($false)))
"wrote $target : $($out.Count - 1) functions (curated=$($stats.curated), doc=$($stats.doc), source=$($stats.src))"

