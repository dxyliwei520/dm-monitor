@echo off
chcp 65001 >nul
setlocal

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [错误] 找不到 csc.exe，需要 .NET Framework 4.x
  exit /b 1
)
if not exist "libs\LibreHardwareMonitorLib.dll" (
  echo [错误] 缺少 libs\LibreHardwareMonitorLib.dll
  echo        请到 https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases
  echo        下载发布包，把 net4x 版本的 DLL 解压到 libs\ 目录
  exit /b 1
)

echo 正在编译...
%CSC% /nologo /target:winexe /platform:anycpu /optimize+ ^
  /out:"DM监控.exe" /win32icon:app.ico /win32manifest:app.manifest ^
  /r:libs\LibreHardwareMonitorLib.dll /r:libs\HidSharp.dll ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ^
  src\DmMonitor.cs

if errorlevel 1 (
  echo [失败] 编译出错
  exit /b 1
)
echo [成功] 已生成 DM监控.exe
echo 提示：运行前请确保已安装 PawnIO 驱动（PawnIO_setup.exe -install -silent）
pause
