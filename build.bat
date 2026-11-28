@echo off
rem Build AoeUnitTool.exe with the C# compiler that ships with Windows (.NET Framework 4.x)
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /codepage:65001 /optimize+ /out:AoeUnitTool.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll src\*.cs
if errorlevel 1 (echo BUILD FAILED & pause & exit /b 1)
echo Built AoeUnitTool.exe
