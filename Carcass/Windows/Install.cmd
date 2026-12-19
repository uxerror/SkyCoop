@echo off
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -STA -ExecutionPolicy RemoteSigned -File "%~dp0Install.ps1"
set "exitCode=%ERRORLEVEL%"
pause
exit /b %exitCode%
