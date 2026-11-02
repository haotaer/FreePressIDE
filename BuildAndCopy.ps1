# ============================================================
#  FreePressIDE 完整编译 + 部署（net9.0-windows 通用 IDE + C# 调试）
#  模式 1: 仅编译（Debug）
#  模式 2: 发布 + 部署到 D:\FreePress\IDE（默认）
#  部署含：FreePressIDE.exe + 全部依赖 dll + netcoredbg 调试引擎
# ============================================================
param([string]$Mode = "")

$script:FreePressBuildFail = $false
# 非交互（提供了 -Mode）时不弹"按任意键"，避免管道/自动化调用阻塞
function Maybe-Pause { if ([string]::IsNullOrWhiteSpace($Mode)) { Pause-Key } }
function Write-Info { Write-Host ("[信息] " + ($args -join ' ')) -ForegroundColor Cyan }
function Write-Ok   { Write-Host ("[成功] " + ($args -join ' ')) -ForegroundColor Green }
function Write-Warn { Write-Host ("[警告] " + ($args -join ' ')) -ForegroundColor Yellow }
function Write-Err  { Write-Host ("[错误] " + ($args -join ' ')) -ForegroundColor Red }
function Fail-Here {
    param([Parameter(Mandatory = $true)][string]$Message,[switch]$NoPause)
    Write-Err $Message; $script:FreePressBuildFail = $true
    if (-not $NoPause) { Pause-Key }; exit 1
}
function Pause-Key { try { if ($Host.Name -notlike 'PowerShell*ISE*') { Write-Host "按任意键继续..." -NoNewline; $null = $Host.UI.RawUI.ReadKey("NoEcho,IncludeKeyDown"); Write-Host "" } } catch { } }

$ProjectDir = $PSScriptRoot.TrimEnd('\') + '\'
$TargetDir  = 'D:\FreePress\IDE'
# netcoredbg 真源（2026-10-27 从 D:\FreePress\DLL\netcoredbg 迁出）。
# DLL\ 是 CAD/UG 的运行期目录，netcoredbg 只被 IDE 拉起，不该待在那里。
# 这里保留候选列表：新位置优先，旧位置兜底，换机/回滚都不会打断构建。
$NetcoreDirCandidates = @(
    'D:\FreePress\packages\netcoredbg.3.2.0',
    'D:\FreePress\DLL\netcoredbg'
)
$NetcoreDir = $NetcoreDirCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1

Write-Host ("=" * 52)
Write-Host "  FreePressIDE 编译工具 (net9.0-windows)"
Write-Host ("=" * 52)
Write-Host ""

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Fail-Here "未在 PATH 找到 dotnet CLI，请安装 .NET 9 SDK 后重试"
}

if ([string]::IsNullOrWhiteSpace($Mode)) {
    Write-Host "请选择模式："
    Write-Host "  1. 仅编译 (Debug)"
    Write-Host "  2. 发布 + 部署到 $TargetDir (默认)"
    $Mode = Read-Host "请输入选择 (1/2，回车默认 2)"
}

Set-Location $ProjectDir
$config = if ($Mode -eq '1') { 'Debug' } else { 'Release' }
Write-Info "编译 FreePressIDE ($config) ..."
dotnet build 'FreePressIDE.csproj' -c $config -v:m
if ($LASTEXITCODE -ne 0) { Fail-Here "FreePressIDE 编译失败" }
Write-Ok "编译完成 [$config]"

if ($Mode -eq '1') {
    Write-Host ""
    $exe = Join-Path $ProjectDir "bin\$config\net9.0-windows\FreePressIDE.exe"
    Write-Ok "产物: $exe"
    Write-Host "退出码 0"
    exit 0
}

# ---------------- 发布 + 部署 ----------------
Write-Host ""; Write-Info "发布到 $TargetDir ..."
if (Test-Path -LiteralPath $TargetDir) {
    Remove-Item -LiteralPath $TargetDir -Recurse -Force -ErrorAction SilentlyContinue
}
New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null
dotnet publish 'FreePressIDE.csproj' -c Release -o $TargetDir -v:m
if ($LASTEXITCODE -ne 0) { Fail-Here "dotnet publish 失败" }

$exe = Join-Path $TargetDir 'FreePressIDE.exe'
if (-not (Test-Path -LiteralPath $exe)) { Fail-Here "未找到发布产物 $exe" }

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
    foreach ($docName in @('USER-GUIDE.html', 'USER-GUIDE.md', 'THEMING.md', 'DEBUGGING.md', 'FLOW-CHECK.md')) {
        $docSrc = Join-Path $docsSrc $docName
        if (Test-Path -LiteralPath $docSrc) {
            Copy-Item -LiteralPath $docSrc -Destination $docsDst -Force
        }
    }
    Write-Ok "已复制文档 -> $docsDst"
}

# ---------------- Smoke 测试 ----------------
Write-Host ""; Write-Info "Smoke 测试 (启动 FreePressIDE.exe) ..."
$smokeStart = Get-Date
$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 7
$alive = Get-Process -Name 'FreePressIDE' -ErrorAction SilentlyContinue
if (-not $alive) {
    Fail-Here "Smoke 测试失败——FreePressIDE.exe 未能存活（请查看事件日志）"
}
Write-Ok "FreePressIDE.exe 成功打开窗口 (pid=$($alive[0].Id))"
Get-Process -Name 'FreePressIDE' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

Write-Host ""
Write-Ok "已部署到 $TargetDir"
Write-Host ""
Write-Host ("=" * 52)
if ($script:FreePressBuildFail) { Write-Host "  FreePressIDE 编译失败" -ForegroundColor Red } else { Write-Host "  FreePressIDE 编译成功" -ForegroundColor Green }
Write-Host ("=" * 52)
Write-Host ""
Maybe-Pause
exit 0
