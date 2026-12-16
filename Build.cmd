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
  dotnet build "TowerDefence.Fika\TowerDefence.Fika.csproj" -c Release -p:PackageCombined=true --nologo "%arg%" > Build.log 2>&1
) else (
  dotnet build "TowerDefence.Fika\TowerDefence.Fika.csproj" -c Release -p:PackageCombined=true --nologo > Build.log 2>&1
)
if errorlevel 1 goto failed
type Build.log
echo.
echo OK. Combined ZIP and SHA256 hashes are in dist.
echo Both plugins are in Ready-Fika\BepInEx\plugins\TowerDefence.
echo Game files were not changed.
pause
popd
exit /b 0
:failed
type Build.log
echo.
echo Build failed. Do not copy previous files from dist or Ready. See Build.log.
:error
pause
popd
exit /b 1
