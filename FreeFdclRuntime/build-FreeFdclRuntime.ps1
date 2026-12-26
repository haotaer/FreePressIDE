# ============================================================================
# FreeFdclRuntime（FDCL / ODCL 兼容层）编译脚本  —— AutoCAD / 中望 / 浩辰 三平台
# ----------------------------------------------------------------------------
# 产物直接写进 IDE 发布目录，不再二次拷贝：
#   D:\FreePressIDE\FreePressIde.Fdcl.dll              AutoCAD 2016~2024（net4.8）
#   D:\FreePressIDE\net8\FreePressIde.Fdcl.dll         AutoCAD 2025+（net8）
#   D:\FreePressIDE\cad\zwcad\FreePressIde.Fdcl.dll    中望 ZWCAD
#   D:\FreePressIDE\cad\gstarcad\FreePressIde.Fdcl.dll 浩辰 GstarCAD
#
# 用法：双击，或 powershell -ExecutionPolicy Bypass -File build-FreeFdclRuntime.ps1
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
        Write-Host ("  FreeFdclRuntime 构建成功  $Summary") -ForegroundColor Green
    } else {
        Write-Host ("  FreeFdclRuntime 构建失败  $Summary") -ForegroundColor Red
    }
    Write-Host ('=' * 60)
    Write-Host ''
    if (-not $NoPause -and -not [Console]::IsInputRedirected) {
        Write-Host '按 Enter 键关闭窗口 ...' -NoNewline
        Read-Host | Out-Null
    }
}

# 每个平台的工程与「产物应该在的位置」（csproj 的 OutputPath 已指向这里）
# 中望 / 浩辰与调试器同目录（<IDE>\cad\<flavor>\），FREEPRESSLOAD 与 IDE 都能一起找到两个 DLL。
$platformsMap = [ordered]@{
    AutoCAD  = @{ Proj = 'FreeFdclRuntime.csproj'; Out = @($ideDir, (Join-Path $ideDir 'net8')); Frameworks = @('net48', 'net8.0-windows') }
    ZWCAD    = @{ Proj = 'Platforms\ZWCAD\FreeFdclRuntime.ZwCad.csproj';         Out = @((Join-Path $ideDir 'cad\zwcad')) }
    GstarCAD = @{ Proj = 'Platforms\GstarCAD\FreeFdclRuntime.GstarCad.csproj';   Out = @((Join-Path $ideDir 'cad\gstarcad')) }
}

Write-Host ('=' * 60)
Write-Host '  FreeFdclRuntime 编译（AutoCAD / 中望 / 浩辰）'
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

        # 多目标工程必须逐个 -f 编译：外层求值时 TargetFramework 为空，
        # OutputPath 的条件不成立，一次 build 只会把产物写进默认 bin 目录。
        if ($item.Frameworks) {
            foreach ($fr in $item.Frameworks) {
                Write-Info "[$p] 编译 $($item.Proj) ($fr) ..."
                & $dotnet build $proj -c Release -f $fr --nologo
                if ($LASTEXITCODE -ne 0) {
                    Write-Err "[$p] 编译失败（$fr，退出码 $LASTEXITCODE）"
                    $failed += $p
                    continue
                }
            }
        }
        else {
            & $dotnet build $proj -c Release --nologo
            if ($LASTEXITCODE -ne 0) {
                Write-Err "[$p] 编译失败（退出码 $LASTEXITCODE）"
                $failed += $p
                continue
            }
        }

        $ok = $true
        foreach ($o in $item.Out) {
            $dll = Join-Path $o 'FreePressIde.Fdcl.dll'
            if (Test-Path -LiteralPath $dll) {
                Write-Ok "[$p] $dll  ($((Get-Item -LiteralPath $dll).Length) 字节)"
            } else {
                Write-Err "[$p] 未找到产物：$dll"
                $ok = $false
            }
        }
        if ($ok) { $built += $p } else { $failed += $p }
    }

    # 独立界面宿主（对话框跑在单独进程里，CAD 不受界面异常影响）
    $hostProj = Join-Path (Split-Path $root -Parent) 'FreeFdclHost\FreeFdclHost.csproj'
    if ($Platforms -contains 'AutoCAD' -and (Test-Path -LiteralPath $hostProj)) {
        Write-Info '[宿主] 编译 FreeFdclHost.exe ...'
        & $dotnet build $hostProj -c Release --nologo
        if ($LASTEXITCODE -ne 0) {
            Write-Err "[宿主] 编译失败（退出码 $LASTEXITCODE）"
            $failed += 'FreeFdclHost'
        }
        else {
            $hostBin = Join-Path (Split-Path $hostProj -Parent) 'bin\Release\net8.0-windows'
            if (Test-Path -LiteralPath $hostBin) {
                Copy-Item -Path (Join-Path $hostBin 'FreeFdclHost.*') -Destination $ideDir -Force
                Write-Ok "[宿主] $ideDir\FreeFdclHost.exe"
            }
        }
    }

    # NX / UG 宿主示例：用 C# 门面在 NX 里弹 FDCL 对话框（不需要 AutoCAD）。
    # 本机没有 NX 托管程序集就跳过，不影响 CAD 侧产物。
    $nxProj = Join-Path $root 'Platforms\NX\FreeFdclRuntime.Nx.csproj'
    if ($Platforms -contains 'AutoCAD' -and (Test-Path -LiteralPath $nxProj)) {
        $nxDir = @(
            'C:\Program Files\Siemens\NX 2406\NXBIN\managed',
            'C:\Program Files\Siemens\NX 2306\NXBIN\managed',
            'C:\Program Files\Siemens\NX 2212\NXBIN\managed',
            'C:\Program Files\Siemens\NX 2007\NXBIN\managed',
            'C:\Program Files\Siemens\NX 12.0\UGII\managed',
            'C:\Program Files\Siemens\NX 8.0\UGII\managed'
        ) | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'NXOpen.dll') } | Select-Object -First 1
        if ($nxDir) {
            Write-Info ('[NX] 编译 NX 宿主示例（NXOpen: ' + $nxDir + '）...')
            & $dotnet build $nxProj -c Release --nologo -p:NxOpenDir="$nxDir"
            if ($LASTEXITCODE -ne 0) {
                Write-Err '[NX] 编译失败（不影响 CAD 侧产物）'
            }
            else {
                $nxDll = Get-ChildItem -Path (Join-Path $root 'Platforms\NX\bin') -Recurse -Filter 'FreePressIde.Fdcl.Nx.dll' -File -ErrorAction SilentlyContinue | Select-Object -First 1
                if ($nxDll) {
                    $nxDest = Join-Path $ideDir 'nx'
                    if (-not (Test-Path -LiteralPath $nxDest)) { New-Item -ItemType Directory -Path $nxDest | Out-Null }
                    Copy-Item -LiteralPath $nxDll.FullName -Destination $nxDest -Force
                    $fdclDll = Join-Path $ideDir 'FreePressIde.Fdcl.dll'
                    if (Test-Path -LiteralPath $fdclDll) { Copy-Item -LiteralPath $fdclDll -Destination $nxDest -Force }
                    Write-Ok ("[NX] " + $nxDest + "\FreePressIde.Fdcl.Nx.dll")
                }
                else {
                    Write-Err '[NX] 未找到 FreePressIde.Fdcl.Nx.dll'
                }
            }
        }
        else {
            Write-Info '[NX] 未检测到 NX 托管程序集，跳过 NX 宿主示例'
        }
    }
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
    Set-DllVersion -Path @("$root\bin\Release","$ideDir","$ideDir\net8","$ideDir\nx","$ideDir\cad\zwcad","$ideDir\cad\gstarcad") -Name @('FreePressIde.Fdcl*.dll','FreeFdclHost.exe') -Recurse
} else {
    Write-Host ('[版本] 找不到 ' + $__dllVerScript + '，跳过版本号写入') -ForegroundColor Yellow
}
if ($failed.Count -eq 0) {
    Complete-Build $true ("平台: " + ($built -join ', '))
} else {
    Complete-Build $false ("失败: " + ($failed -join ', '))
}
