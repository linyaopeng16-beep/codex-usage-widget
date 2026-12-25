@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "ps=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if exist "%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe" set "ps=%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
if not "%~1"=="" goto arguments
"%ps%" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Install.ps1" -AskStartup
set "rc=%ERRORLEVEL%"
echo.
pause
exit /b %rc%
:arguments
"%ps%" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "%~dp0Install.ps1" %*
exit /b %ERRORLEVEL%
