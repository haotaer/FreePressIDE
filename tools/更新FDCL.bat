@echo off
chcp 65001 >nul
echo === FreePress FDCL 更新 ===
tasklist /FI "IMAGENAME eq acad.exe" | find /I "acad.exe" >nul
if not errorlevel 1 (
  echo [停止] 检测到 AutoCAD 正在运行，请先全部关闭再运行本脚本。
  pause
  exit /b 1
)
if not exist "D:\FreePress\FreePressIde.Fdcl.new.dll" (
  echo [停止] 找不到新版本 D:\FreePress\FreePressIde.Fdcl.new.dll
  pause
  exit /b 1
)
move /Y "D:\FreePress\FreePressIde.Fdcl.new.dll" "D:\FreePress\FreePressIde.Fdcl.dll"
if errorlevel 1 ( echo [失败] 替换失败，可能仍被占用。 & pause & exit /b 1 )
copy /Y "D:\FreePress\FreePressIde.Fdcl.dll" "D:\FreePressProjects\C#.netFreePressIDE\tools\ui-preview\bin\Release\net48\FreePressIde.Fdcl.dll" >nul
echo [完成] 已更新 D:\FreePress\FreePressIde.Fdcl.dll
pause
