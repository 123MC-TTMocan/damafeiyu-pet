@echo off
chcp 65001 >nul
cd /d "%~dp0src"
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /target:winexe /out:"%~dp0大肥鱼.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/reference:C:\Windows\assembly\GAC_MSIL\System.Speech\3.0.0.0__31bf3856ad364e35\System.Speech.dll" Pet.cs ChatForms.cs
if errorlevel 1 (echo 编译失败 & pause) else (echo 编译完成 & pause)
