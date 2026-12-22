@echo off
setlocal

set "ROOT=%~dp0"
set "OUT=%ROOT%artifacts\publish-local"
set "RID=win-x64"

where dotnet >nul 2>nul
if errorlevel 1 (
    echo ERROR: .NET SDK is not installed or dotnet is not on PATH.
    exit /b 1
)

if exist "%OUT%" rmdir /s /q "%OUT%"
mkdir "%OUT%"
if errorlevel 1 exit /b 1

echo Publishing Keincheck Hub (framework-dependent, single-file, %RID%)...
dotnet publish "%ROOT%Keincheck.Hub\Keincheck.Hub.csproj" -c Release -r %RID% --self-contained false -p:PublishSingleFile=true -p:UseAppHost=true -o "%OUT%"
if errorlevel 1 goto :failed

echo Publishing keincheck-connect shim (Native AOT, %RID%)...
dotnet publish "%ROOT%Keincheck.Connect\Keincheck.Connect.csproj" -c Release -r %RID% -o "%OUT%"
if errorlevel 1 goto :failed

echo.
echo Build complete. Start:
echo   "%OUT%\Keincheck.Hub.exe"
echo.
echo The folder also contains keincheck-connect.exe, required by the AI MCP setup.
echo This build requires the .NET 10 Desktop Runtime.
exit /b 0

:failed
echo.
echo ERROR: publish failed.
exit /b 1
