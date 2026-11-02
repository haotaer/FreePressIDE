# ============================================================================
# FreeDebugger（CAD 侧调试器）编译脚本
# 产出：bin\Release\FreeLispDebugger.dll（net4.8，供 AutoCAD NETLOAD）
# 说明：仅普通 Release 构建，无加密 / 混淆
# ============================================================================
$ErrorActionPreference = "Stop"

$dotnet = "C:\Program Files\dotnet\dotnet.exe"
$proj   = Join-Path $PSScriptRoot "FreeDebugger.csproj"

if (-not (Test-Path -LiteralPath $dotnet)) {
    throw "未找到 dotnet：$dotnet"
}

& $dotnet build $proj -c Release --nologo
if ($LASTEXITCODE -ne 0) {
    throw "FreeDebugger 编译失败，退出码 $LASTEXITCODE"
}

$dll = Join-Path $PSScriptRoot "bin\Release\FreeLispDebugger.dll"
Write-Host "FreeDebugger 构建完成：$dll"
