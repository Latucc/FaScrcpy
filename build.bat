@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo -target:winexe -platform:anycpu -optimize+ -win32icon:"icon.ico" -resource:"icon.ico",FaScrcpy.icon.ico -out:"X:\EXE\scrcpy\FaScrcpy.exe" -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Web.Extensions.dll FaScrcpy.cs
if errorlevel 1 pause
