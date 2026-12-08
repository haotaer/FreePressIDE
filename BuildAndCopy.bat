@echo off
rem ============================================================
rem  FreePressIde 编译脚本（调用 BuildAndCopy.ps1）
rem  收尾由 ps1 负责：成功绿色 / 失败红色横幅，并停住不关窗。
rem  自动化调用：BuildAndCopy.bat 1   （模式 1 仅编译，不等待按键）
rem ============================================================
chcp 65001 >nul
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0BuildAndCopy.ps1" %*
set "RC=%ERRORLEVEL%"
rem ps1 在非交互模式下不等待按键；双击运行时如果命令行仍未停住，这里兜底
if "%~1"=="" if not defined FREEPRESS_NO_PAUSE pause
endlocal & exit /b %RC%
