@echo off
REM Approve the Super Tia worker starter in TIA Portal (the host asks for administrator rights itself).
setlocal
set "HOST=%~dp0..\bin\Release\SuperTia.McpServer.exe"
if not exist "%HOST%" set "HOST=%~dp0..\bin\Debug\SuperTia.McpServer.exe"
if not exist "%HOST%" (
    echo Super Tia worker not built: %~dp0..\bin\Release\SuperTia.McpServer.exe is missing.
    pause
    exit /b 1
)
"%HOST%" approve %*
echo.
pause
