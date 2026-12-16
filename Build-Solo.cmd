@echo off
setlocal
pushd "%~dp0" || exit /b 1
where dotnet >nul 2>nul
if errorlevel 1 (
  echo .NET SDK not found.
  goto error
)
set "arg="
if not "%~1"=="" set "arg=-p:GameRoot=%~f1"
if defined arg (
  dotnet build "TowerDefence\TowerDefence.csproj" -c Release -p:PackageSolo=true --nologo "%arg%" > Build-Solo.log 2>&1
) else (
  dotnet build "TowerDefence\TowerDefence.csproj" -c Release -p:PackageSolo=true --nologo > Build-Solo.log 2>&1
)
if errorlevel 1 goto failed
type Build-Solo.log
echo.
echo OK. Solo ZIP and checksums are in dist.
echo Game files were not changed.
pause
popd
exit /b 0
:failed
type Build-Solo.log
echo.
echo Build failed. Do not copy previous files from dist. See Build-Solo.log.
:error
pause
popd
exit /b 1
