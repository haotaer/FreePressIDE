# ============================================================================
# FreeDebugger（CAD 侧调试器）编译脚本  —— AutoCAD / 中望 / 浩辰 三平台
# ----------------------------------------------------------------------------
# 产物直接写进 IDE 发布目录，不再二次拷贝（文件名都是 FreeDebugger.dll）：
#   D:\FreePressIDE\FreeDebugger.dll               AutoCAD 2016~2024（net4.8）
#   D:\FreePressIDE\cad\zwcad\FreeDebugger.dll      中望 ZWCAD
#   D:\FreePressIDE\cad\gstarcad\FreeDebugger.dll   浩辰 GstarCAD
#
# 用法：双击，或 powershell -ExecutionPolicy Bypass -File build-FreeDebugger.ps1
#       自动化调用加 -NoPause（不等待回车）
#       只要某一个平台：-Platforms ZWCAD
# ============================================================================
param(
    [switch]$NoPause,
    [ValidateSet('AutoCAD', 'ZWCAD', 'GstarCAD')]
    [string[]]$Platforms = @('AutoCAD', 'ZWCAD', 'GstarCAD')
)

$ErrorActionPreference = 'Stop'
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$root   = $PSScriptRoot
$ideDir = 'D:\FreePressIDE'

function Write-Info { Write-Host ('[信息] ' + ($args -join ' ')) -ForegroundColor Cyan }
function Write-Ok   { Write-Host ('[成功] ' + ($args -join ' ')) -ForegroundColor Green }
function Write-Warn { Write-Host ('[警告] ' + ($args -join ' ')) -ForegroundColor Yellow }
function Write-Err  { Write-Host ('[错误] ' + ($args -join ' ')) -ForegroundColor Red }

# 统一的收尾：成功绿色 / 失败红色，并停住不关窗（-NoPause 时不等待）
function Complete-Build {
    param([bool]$Ok, [string]$Summary)
    Write-Host ''
    Write-Host ('=' * 60)
    if ($Ok) {
        Write-Host ("  FreeDebugger 构建成功  $Summary") -ForegroundColor Green
    } else {
        Write-Host ("  FreeDebugger 构建失败  $Summary") -ForegroundColor Red
    }
    Write-Host ('=' * 60)
    Write-Host ''
    if (-not $NoPause -and -not [Console]::IsInputRedirected) {
        Write-Host '按 Enter 键关闭窗口 ...' -NoNewline
        Read-Host | Out-Null
    }
}

# 每个平台的工程与「产物应该在的位置」（csproj 的 OutputPath 已指向这里）
# 中望 / 浩辰落在 <IDE>\cad\<flavor>\，和 IDE 侧 CadBootstrap.PluginDirectory 完全一致：
# 「加载到 CAD」直接 NETLOAD 这个文件，手工 NETLOAD 也走同一份，不会出现两份旧拷贝。
$platformsMap = [ordered]@{
    AutoCAD  = @{ Proj = 'FreeDebugger.csproj';                              Out = @($ideDir) }
    ZWCAD    = @{ Proj = 'Platforms\ZWCAD\FreeDebugger.ZwCad.csproj';        Out = @((Join-Path $ideDir 'cad\zwcad')) }
    GstarCAD = @{ Proj = 'Platforms\GstarCAD\FreeDebugger.GstarCad.csproj';  Out = @((Join-Path $ideDir 'cad\gstarcad')) }
}

# NETLOAD 时同目录必须能找到 native 依赖
$interop = Join-Path $ideDir 'x64\SQLite.Interop.dll'

Write-Host ('=' * 60)
Write-Host '  FreeDebugger 编译（AutoCAD / 中望 / 浩辰）'
Write-Host ('=' * 60)
Write-Host ''

if (-not (Test-Path -LiteralPath $ideDir)) {
    Write-Warn "IDE 目录不存在：$ideDir（先发布一次 IDE，或手动建目录）"
    New-Item -ItemType Directory -Force -Path $ideDir | Out-Null
}

$failed = @()
$built  = @()

try {
    if (-not (Test-Path -LiteralPath $dotnet)) { throw "未找到 dotnet：$dotnet" }

    foreach ($p in $platformsMap.Keys) {
        if ($Platforms -notcontains $p) { continue }
        $item = $platformsMap[$p]
        $proj = Join-Path $root $item.Proj

        Write-Info "[$p] 编译 $($item.Proj) ..."
        if (-not (Test-Path -LiteralPath $proj)) {
            Write-Err "[$p] 工程不存在：$proj"
            $failed += $p
            continue
        }

        & $dotnet build $proj -c Release --nologo
        if ($LASTEXITCODE -ne 0) {
            Write-Err "[$p] 编译失败（退出码 $LASTEXITCODE）"
            $failed += $p
            continue
        }

        $ok = $true
        foreach ($o in $item.Out) {
            $dll = Join-Path $o 'FreeDebugger.dll'
            if (Test-Path -LiteralPath $dll) {
                Write-Ok "[$p] $dll  ($((Get-Item -LiteralPath $dll).Length) 字节)"
            } else {
                Write-Err "[$p] 未找到产物：$dll"
                $ok = $false
            }
        }
        if ($ok) { $built += $p } else { $failed += $p }
    }

    if ($Platforms -contains 'AutoCAD') {
        if (Test-Path -LiteralPath $interop) {
            Write-Ok "native 依赖就位：$interop"
        } else {
            Write-Warn "缺少 $interop（CAD 里用 SQLite 索引时会报错）"
        }
    }

    $dll = Join-Path $PSScriptRoot "bin\Release\FreeDebugger.dll"
    Write-Host "FreeDebugger 构建完成：$dll" -ForegroundColor Green
}
catch {
    Write-Err $_.Exception.Message
    if ($failed -notcontains '脚本') { $failed += '脚本' }
}

Write-Host ''
# ---- 给编译后的 DLL/EXE 写版本号（版本号在 BuildScripts\dll-version.txt，也可用 -Version 或 $env:FREEPRESS_DLL_VERSION 覆盖）----
$__dllVerScript = 'D:\FreePressProjects\BuildScripts\Set-DllVersion.ps1'
if (Test-Path -LiteralPath $__dllVerScript) {
    . $__dllVerScript
    Set-DllVersion -Path @("$PSScriptRoot\bin\Release","$ideDir","$ideDir\cad\zwcad","$ideDir\cad\gstarcad") -Name @('FreeDebugger.dll') -Recurse
} else {
    Write-Host ('[版本] 找不到 ' + $__dllVerScript + '，跳过版本号写入') -ForegroundColor Yellow
}
if ($failed.Count -eq 0) {
    Complete-Build $true ("平台: " + ($built -join ', '))
} else {
    Complete-Build $false ("失败: " + ($failed -join ', '))
}
