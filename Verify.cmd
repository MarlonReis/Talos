@echo off
setlocal
cd /d "%~dp0"
set "CHECK_MODE=test"
if /i "%~1"=="all" set "CHECK_MODE=all"
if /i "%~1"=="quality" set "CHECK_MODE=quality"
if /i "%~1"=="pack" set "CHECK_MODE=pack"
if /i "%~1"=="release" set "CHECK_MODE=release"
if not "%~1"=="" if /i not "%~1"=="%CHECK_MODE%" (
  echo Usage: Verify.cmd [test^|quality^|pack^|all^|release]
  exit /b 2
)
where dotnet >nul 2>&1
if errorlevel 1 (
  echo Install the Microsoft .NET 10 SDK and reopen this terminal.
  exit /b 1
)
set "NEED_LOCKS="
for %%D in (src tests examples tools) do (
  for /d %%P in ("%%D\TalosStep*") do (
    if exist "%%~P\%%~nxP.csproj" if not exist "%%~P\packages.lock.json" set "NEED_LOCKS=1"
  )
)
if defined NEED_LOCKS (
  echo Creating package locks. Review the inventory before using these locks in CI.
  dotnet run --project tools\TalosStep.Build -c Release -- bootstrap
  if errorlevel 1 exit /b 1
)
dotnet run --project tools\TalosStep.Build -c Release -- %CHECK_MODE%
exit /b %ERRORLEVEL%
