# ============================================================================
# FreeDebugger（CAD 侧调试器）编译脚本
# 产出：bin\Release\FreeLispDebugger.dll（net4.8，供 AutoCAD NETLOAD）
# 说明：仅普通 Release 构建，无加密 / 混淆
# 用法：双击或 powershell -File build-FreeDebugger.ps1
#      自动化调用可加 -NoPause 避免等待按键
# ============================================================================
param([switch]$NoPause)
$ErrorActionPreference = "Stop"

function Wait-BeforeExit {
    param([int]$Code = 0)
    # 编译结束不自动关窗：默认停住等用户按回车，-NoPause 时跳过（给 CI/脚本用）
    if (-not $NoPause -and -not [Console]::IsInputRedirected) {
        Write-Host ""
        Read-Host "构建结束，按 Enter 键关闭窗口"
    }
    exit $Code
}

$dotnet = "C:\Program Files\dotnet\dotnet.exe"
$proj   = Join-Path $PSScriptRoot "FreeDebugger.csproj"

try {
    if (-not (Test-Path -LiteralPath $dotnet)) {
        throw "未找到 dotnet：$dotnet"
    }

    & $dotnet build $proj -c Release --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "FreeDebugger 编译失败，退出码 $LASTEXITCODE"
    }

    $dll = Join-Path $PSScriptRoot "bin\Release\FreeLispDebugger.dll"
    Write-Host "FreeDebugger 构建完成：$dll" -ForegroundColor Green
}
catch {
    Write-Host ""
    Write-Host "构建失败：$($_.Exception.Message)" -ForegroundColor Red
    Wait-BeforeExit 1
}

Wait-BeforeExit 0
