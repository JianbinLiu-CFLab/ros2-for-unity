@echo off
setlocal DisableDelayedExpansion
for %%P in (pwsh.exe) do set "R2FU_HOST_ENGINE=%%~$PATH:P"
if defined R2FU_HOST_ENGINE goto run
set "PSModulePath="
set "R2FU_HOST_ENGINE=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
:run
"%R2FU_HOST_ENGINE%" -NoProfile -NonInteractive -File %*
exit /b %ERRORLEVEL%
