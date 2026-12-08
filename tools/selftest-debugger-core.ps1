# ============================================================================
# FreeDebugger 自测（命名空间 FreePress.Debugger -> FreePress.Debugger 之后）
# 不需要 AutoCAD：只验证 Core 纯逻辑、桥目录、内嵌资源名与类型可达性。
# 用法：powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\selftest-debugger-core.ps1
#      （用 Windows PowerShell 5.1，它跑在 .NET Framework 4.8 上，与 dll 目标框架一致）
# ============================================================================
$ErrorActionPreference = 'Stop'
$script:pass = 0
$script:fail = 0

function Assert($cond, $name, $detail) {
    if ($cond) { $script:pass++; Write-Host ("PASS  " + $name) -ForegroundColor Green }
    else { $script:fail++; Write-Host ("FAIL  " + $name + "   " + $detail) -ForegroundColor Red }
}

$dll = (Resolve-Path (Join-Path $PSScriptRoot '..\FreeDebugger\bin\Release\FreeDebugger.dll')).Path

# --- 隔离临时目录：验证 %TEMP% 目录换名迁移 -------------------------------
$iso = Join-Path ([IO.Path]::GetTempPath()) ('fp-ns-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $iso -Force | Out-Null
$legacyBridge = Join-Path $iso 'FreeLispDebugger\bridge'
New-Item -ItemType Directory -Path $legacyBridge -Force | Out-Null
Set-Content -Path (Join-Path $legacyBridge 'marker.txt') -Value 'legacy' -Encoding ASCII
$env:TMP = $iso
$env:TEMP = $iso

# ObjectARX 参考程序集：LispCheckResult 的诊断集合类型链到 AcDbMgd，
# 不预加载会在读 Diagnostics 时抛 FileNotFoundException。有就加载，没有就跳过那几项。
$arxLoaded = $false
$arxDir = 'D:\ObjectARX\ObjectARX 2015\inc'
if (Test-Path -LiteralPath $arxDir) {
    try {
        foreach ($n in 'AcCoreMgd.dll', 'AcDbMgd.dll', 'AcMgd.dll') {
            [Reflection.Assembly]::LoadFrom((Join-Path $arxDir $n)) | Out-Null
        }
        $arxLoaded = $true
    } catch {
        $arxLoaded = $false
    }
}

$asm = [Reflection.Assembly]::LoadFrom($dll)

# --- 程序集与命名空间 ------------------------------------------------------
Assert ($asm.GetName().Name -eq 'FreeDebugger') '程序集名 FreeDebugger' $asm.GetName().Name

try { $types = $asm.GetTypes() }
catch [Reflection.ReflectionTypeLoadException] { $types = @($_.Exception.Types | Where-Object { $_ }) }

$nsAll = @($types | ForEach-Object { $_.Namespace } | Where-Object { $_ } | Sort-Object -Unique)
$oldNs = @($nsAll | Where-Object { $_ -like 'FreePress.Debugger*' })
$newNs = @($nsAll | Where-Object { $_ -like 'FreePress.Debugger*' })
Assert ($oldNs.Count -eq 0) '无旧命名空间残留' ($oldNs -join ',')
Assert ($newNs.Count -ge 3) '新命名空间齐全(Core/AutoCAD/UI)' ($newNs -join ',')

function TypeOk($fullName) {
    try { return ($null -ne $asm.GetType($fullName, $false)) } catch { return $false }
}
Assert (TypeOk 'FreePress.Debugger.Core.LispBridge') 'Core 类型可达' ''
Assert (TypeOk 'FreePress.Debugger.AutoCAD.LispDebuggerCommands') 'AutoCAD 类型可达' ''
Assert (TypeOk 'FreePress.Debugger.UI.LispDebuggerForm') 'UI 类型可达' ''

# --- 桥目录与迁移 ----------------------------------------------------------
$bridge = $asm.GetType('FreePress.Debugger.Core.LispBridge')
$root = $bridge.GetProperty('RootDirectory').GetValue($null, $null)
Assert ($root -like '*FreeDebugger\bridge') '桥目录指向 FreeDebugger' $root
Assert (Test-Path (Join-Path $iso 'FreeDebugger\bridge\marker.txt')) '旧目录整棵已迁移' $root
Assert (-not (Test-Path (Join-Path $iso 'FreeLispDebugger'))) '旧目录已不存在' ''

# --- 语法检查（纯逻辑，不碰 CAD）------------------------------------------
# 注意：LispCheckResult 的成员类型链到 AcDbMgd，反射读属性会触发依赖加载，
# 所以这里只验证"能跑通 + 返回类型正确"，不读它的集合属性。
$checker = $asm.GetType('FreePress.Debugger.Core.LispSyntaxChecker')
$mCheck = $checker.GetMethod('Check')
$good = $mCheck.Invoke($null, @("(defun fp-demo (x) (+ x 1))`r`n(princ (fp-demo 2))`r`n"))
Assert (($null -ne $good) -and ($good.GetType().FullName -eq 'FreePress.Debugger.Core.LispCheckResult')) '语法检查返回新命名空间类型' $good.GetType().FullName
Assert ($good.GetType().GetProperty('TopLevelFormCount').GetValue($good, $null) -eq 2) '顶层表单计数=2' ''

$bad = $mCheck.Invoke($null, @('(defun fp-bad (x) (+ x 1)'))
if ($arxLoaded) {
    $badCount = $bad.GetType().GetProperty('Diagnostics').GetValue($bad, $null).Count
    Assert ($badCount -gt 0) '未闭合括号被检出' ("diag=" + $badCount)
} else {
    Write-Host 'SKIP  未闭合括号诊断计数（未找到 ObjectARX 参考程序集）' -ForegroundColor Yellow
}

# --- 格式化（纯字符串进出）-------------------------------------------------
$formatter = $asm.GetType('FreePress.Debugger.Core.LispFormatter')
$formatted = $formatter.GetMethod('Format').Invoke($null, @('(defun fp-fmt (x)(+ x 1))', "`r`n"))
Assert (($formatted -is [string]) -and ($formatted -like '*defun fp-fmt*')) '格式化器可运行' ([string]$formatted).Substring(0, [Math]::Min(40, ([string]$formatted).Length))

# --- 内嵌 AutoLISP 函数表 --------------------------------------------------
$resNames = $asm.GetManifestResourceNames()
$expectRes = 'FreePress.Debugger.Core.Data.AutoLispFunctions.tsv'
Assert ($resNames -contains $expectRes) '内嵌资源名已同步' ($resNames -join ',')

$dbType = $asm.GetType('FreePress.Debugger.Core.LispFunctionDatabase')
$db = $dbType.GetProperty('Instance').GetValue($null, $null)
$hasPrinc = $dbType.GetMethod('Contains').Invoke($db, @('princ'))
Assert ($hasPrinc -eq $true) '函数表可读(princ)' ''
$tip = $dbType.GetMethod('GetCallTip').Invoke($db, @('strcat'))
Assert (-not [string]::IsNullOrWhiteSpace($tip)) '调用提示可读(strcat)' ([string]$tip)

# --- 清理 ------------------------------------------------------------------
Remove-Item -LiteralPath $iso -Recurse -Force -ErrorAction SilentlyContinue

Write-Host ""
Write-Host ("RESULT: pass=" + $script:pass + " fail=" + $script:fail) -ForegroundColor Cyan
if ($script:fail -gt 0) { exit 1 }
exit 0
