# ============================================================
#  FreePressIDE 完整编译 + 部署（net9.0-windows 通用 IDE + C# 调试）
#  模式 1: 仅编译（Debug）
#  模式 2: 发布 + 部署到 D:\FreePressIDE（默认；该目录在 FreePress 仓库之外）
#  部署含：FreePressIDE.exe + 全部依赖 dll + netcoredbg 调试引擎
#
#  收尾约定：成功 = 绿色横幅，失败 = 红色横幅；结束停住不关窗。
#            自动化调用传 -Mode 即不等待回车（保持原有非交互行为）。
# ============================================================
param([string]$Mode = "", [switch]$NoPause)

$script:FreePressBuildFail = $false
$script:Interactive = ([string]::IsNullOrWhiteSpace($Mode)) -and (-not $NoPause)

function Write-Info { Write-Host ("[信息] " + ($args -join ' ')) -ForegroundColor Cyan }
function Write-Ok   { Write-Host ("[成功] " + ($args -join ' ')) -ForegroundColor Green }
function Write-Warn { Write-Host ("[警告] " + ($args -join ' ')) -ForegroundColor Yellow }
function Write-Err  { Write-Host ("[错误] " + ($args -join ' ')) -ForegroundColor Red }
function Pause-Key { try { if ($Host.Name -notlike 'PowerShell*ISE*') { Write-Host "按任意键继续..." -NoNewline; $null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown"); Write-Host "" } } catch { } }

# 统一收尾：不管成功失败都走到这里，绿/红横幅 + 停住不关窗
function Complete-Build {
    param([bool]$Ok, [string]$Summary)
    Write-Host ""
    Write-Host ("=" * 52)
    if ($Ok) { Write-Host ("  FreePressIDE 编译成功  $Summary") -ForegroundColor Green }
    else     { Write-Host ("  FreePressIDE 编译失败  $Summary") -ForegroundColor Red }
    Write-Host ("=" * 52)
    Write-Host ""
    if ($script:Interactive -and -not [Console]::IsInputRedirected) { Pause-Key }
}

$ProjectDir = $PSScriptRoot.TrimEnd('\') + '\'
# 最终输出目录：仓库外（D:\FreePressIDE 不再是 git 仓库，产物不进版本库）
$TargetDir  = 'D:\FreePressIDE'
# netcoredbg 真源（2026-10-27 从 D:\FreePress\DLL\netcoredbg 迁出）。
# DLL\ 是 CAD/UG 的运行期目录，netcoredbg 只被 IDE 拉起，不该待在那里。
# 这里保留候选列表：新位置优先，旧位置兜底，换机/回滚都不会打断构建。
$NetcoreDirCandidates = @(
    'D:\FreePressProjects\packages\netcoredbg.3.2.0',
    'D:\FreePress\DLL\netcoredbg'
)
$NetcoreDir = $NetcoreDirCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1

$summary = ''

Write-Host ("=" * 52)
Write-Host "  FreePressIDE 编译工具 (net9.0-windows)"
Write-Host ("=" * 52)
Write-Host ""

try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw "未在 PATH 找到 dotnet CLI，请安装 .NET 9 SDK 后重试"
    }

    if ([string]::IsNullOrWhiteSpace($Mode)) {
        Write-Host "请选择模式："
        Write-Host "  1. 仅编译 (Debug)"
        Write-Host "  2. 发布 + 部署到 $TargetDir (默认)"
        $Mode = Read-Host "请输入选择 (1/2，回车默认 2)"
        if ([string]::IsNullOrWhiteSpace($Mode)) { $Mode = '2' }
        $script:Interactive = $true
    }

    Set-Location $ProjectDir
    $config = if ($Mode -eq '1') { 'Debug' } else { 'Release' }
    Write-Info "编译 FreePressIDE ($config) ..."
    dotnet build 'FreePressIDE.csproj' -c $config -v:m
    if ($LASTEXITCODE -ne 0) { throw "FreePressIDE 编译失败（退出码 $LASTEXITCODE）" }
    Write-Ok "编译完成 [$config]"

    if ($Mode -eq '1') {
        Write-Host ""
        $summary = "仅编译 [$config]"
        Write-Ok "产物: $(Join-Path $ProjectDir "bin\$config\net9.0-windows\FreePressIDE.exe")"
    }
    else {
        # ---------------- 发布 + 部署 ----------------
        Write-Host ""; Write-Info "发布到 $TargetDir ..."
        if (Test-Path -LiteralPath $TargetDir) {
            Remove-Item -LiteralPath $TargetDir -Recurse -Force -ErrorAction SilentlyContinue
        }
        New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null
        dotnet publish 'FreePressIDE.csproj' -c Release -o $TargetDir -v:m
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败（退出码 $LASTEXITCODE）" }

        $exe = Join-Path $TargetDir 'FreePressIDE.exe'
        if (-not (Test-Path -LiteralPath $exe)) { throw "未找到发布产物 $exe" }

        # CAD 侧插件：两个子工程的 OutputPath 已直接指向发布目录，这里只触发编译（不拷贝文件）
        Write-Host ""; Write-Info "编译 CAD 侧插件（直接输出到 $TargetDir）..."
        $cadBuilds = @(
            @{ Name = 'FreeDebugger';    Script = Join-Path $ProjectDir 'FreeDebugger\build-FreeDebugger.ps1';      Dll = 'FreeDebugger.dll' },
            @{ Name = 'FreeFdclRuntime'; Script = Join-Path $ProjectDir 'FreeFdclRuntime\build-FreeFdclRuntime.ps1'; Dll = 'FreePressIde.Fdcl.dll' }
        )
        foreach ($cb in $cadBuilds) {
            if (-not (Test-Path -LiteralPath $cb.Script)) {
                Write-Warn "$($cb.Name)：未找到构建脚本 $($cb.Script)"
                continue
            }
            & $cb.Script -NoPause -Platforms AutoCAD, ZWCAD, GstarCAD | Out-Null
            $dllPath = Join-Path $TargetDir $cb.Dll
            if (Test-Path -LiteralPath $dllPath) {
                Write-Ok "$($cb.Name) -> $dllPath  ($((Get-Item -LiteralPath $dllPath).Length) 字节)"
            } else {
                Write-Warn "$($cb.Name) 编译未产出 $dllPath（不影响 IDE 本体）"
            }
        }

        # 打包 netcoredbg 调试引擎（IDE 从程序集同目录 netcoredbg\ 查找）
        Write-Info "打包 netcoredbg 调试引擎..."
        $dstNc = Join-Path $TargetDir 'netcoredbg'
        if ($NetcoreDir -and (Test-Path -LiteralPath $NetcoreDir)) {
            Copy-Item -LiteralPath $NetcoreDir -Destination $dstNc -Recurse -Force
            Write-Ok "已复制 netcoredbg -> $dstNc  (from $NetcoreDir)"
        } else {
            Write-Warn "未找到 netcoredbg，已尝试：$($NetcoreDirCandidates -join ' ; ')。部署版调试功能不可用"
        }

        # 使用说明：跟 exe 一起走，「帮助 → 使用说明」才打得开（IDE 沿程序目录向上找 docs\USER-GUIDE.html）
        $docsSrc = Join-Path $ProjectDir 'docs'
        if (Test-Path -LiteralPath $docsSrc) {
            $docsDst = Join-Path $TargetDir 'docs'
            New-Item -ItemType Directory -Force -Path $docsDst | Out-Null
            foreach ($docName in @('USER-GUIDE.html', 'USER-GUIDE.md', 'THEMING.md', 'DEBUGGING.md', 'FLOW-CHECK.md', 'CPP-DEV-GUIDE.md', 'FDCL-GUIDE.md', 'FDCL-UI-API.md', 'FDCL-CAD-API.md', 'FDCL-MIGRATION.md', 'ODCL-COMPAT-FUNCTIONS.md', 'IDE-LISP-补全与诊断.md', 'OPENDCL-COMPAT.md', 'THIRD-PARTY-NOTICES.md', 'IDE-DCL-函数资料.md', 'PROJECT-MGMT-2026-12-09.md', 'PROJECT-MGMT-2.0-2026-12-09.md', 'FDCL-BINARY-2026-12-09.md')) {
                $docSrc = Join-Path $docsSrc $docName
                if (Test-Path -LiteralPath $docSrc) {
                    Copy-Item -LiteralPath $docSrc -Destination $docsDst -Force
                }
            }
            Write-Ok "已复制文档 -> $docsDst"
        }

        # 开源合规：许可证/第三方声明跟部署目录一起走，避免发布包只有二进制没有版权信息
        foreach ($legalName in @('LICENSE', 'NOTICE.md', 'NOTICE.en.md', 'README.md')) {
            $legalSrc = Join-Path $ProjectDir $legalName
            if (Test-Path -LiteralPath $legalSrc) {
                Copy-Item -LiteralPath $legalSrc -Destination $TargetDir -Force
            }
        }
        $licenseSrc = Join-Path $ProjectDir 'LICENSES'
        if (Test-Path -LiteralPath $licenseSrc) {
            $licenseDst = Join-Path $TargetDir 'LICENSES'
            New-Item -ItemType Directory -Force -Path $licenseDst | Out-Null
            Copy-Item -Path (Join-Path $licenseSrc '*') -Destination $licenseDst -Force
            Write-Ok "已复制许可证/第三方声明 -> $licenseDst"
        }

        # 示例 LSP：部署目录会被整体重建，examples 要跟着走，否则 (load ".../examples/xxx.lsp") 找不到
        $exSrc = Join-Path $ProjectDir 'examples'
        if (Test-Path -LiteralPath $exSrc) {
            $exDst = Join-Path $TargetDir 'examples'
            New-Item -ItemType Directory -Force -Path $exDst | Out-Null
            Copy-Item -Path (Join-Path $exSrc '*.lsp') -Destination $exDst -Force -ErrorAction SilentlyContinue
            Write-Ok "已复制示例 LSP -> $exDst"
        }

        # ---------------- Smoke 测试 ----------------
        Write-Host ""; Write-Info "Smoke 测试 (启动 FreePressIDE.exe) ..."
        $p = Start-Process -FilePath $exe -PassThru
        Start-Sleep -Seconds 7
        $alive = Get-Process -Name 'FreePressIDE' -ErrorAction SilentlyContinue
        if (-not $alive) {
            throw "Smoke 测试失败——FreePressIDE.exe 未能存活（请查看事件日志）"
        }
        Write-Ok "FreePressIDE.exe 成功打开窗口 (pid=$($alive[0].Id))"
        Get-Process -Name 'FreePressIDE' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

        Write-Host ""
        Write-Ok "已部署到 $TargetDir"
        $summary = "已部署 $TargetDir"
    }
}
catch {
    Write-Err $_.Exception.Message
    $script:FreePressBuildFail = $true
    $summary = $_.Exception.Message
}

# ---- 给编译后的 DLL/EXE 写版本号（版本号在 BuildScripts\dll-version.txt，也可用 -Version 或 $env:FREEPRESS_DLL_VERSION 覆盖）----
$__dllVerScript = 'D:\FreePressProjects\BuildScripts\Set-DllVersion.ps1'
if (Test-Path -LiteralPath $__dllVerScript) {
    . $__dllVerScript
    Set-DllVersion -Path @("$TargetDir") -Name @('FreePressIDE.exe','FreeDebugger.dll','FreePressIde.Fdcl*.dll','FreeFdclHost.exe','FreePress*.dll') -Recurse
} else {
    Write-Host ('[版本] 找不到 ' + $__dllVerScript + '，跳过版本号写入') -ForegroundColor Yellow
}
Complete-Build (-not $script:FreePressBuildFail) $summary


