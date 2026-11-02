@echo off
rem ============================================================
rem  FreePressIde 编译脚本（调用 BuildAndCopy.ps1）
rem ============================================================
chcp 65001 >nul
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0BuildAndCopy.ps1"
endlocal
