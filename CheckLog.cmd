@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "TDROOT=Z:\Base\2.TowerDefence"
if not "%~1"=="" set "TDROOT=%~f1"
set "TDIN=%TDROOT%\BepInEx\LogOutput.log"
set "TDOUT=%CD%\TD-Test.log"
if not exist "%TDIN%" (
  echo Missing "%TDIN%"
  goto failed
)
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $match='\[TD( Fika| Wave| Difficulty| Time| Enemy| Boundary| Spawn| AI| Kaban| Loot| Secret)?\]|Loading \[023037-TowerDefence|Loading \[Fika.Core|No ServerId found|Fika(Server|Client) has created|Started Fika Server|Running (new|old) spawn system|All players are loaded|Local player created|HARMONY ERROR|\[(Error|Fatal)\s*:[^\]]*(023037-TowerDefence(Fika)?|BepInEx|Harmony|CoopGame|HostGameController|ClientGameController|NetManagerUtils)\]|(Could not load|Skipping|Error loading).*TowerDefence'; $lines=@(Get-Content -LiteralPath $env:TDIN -Encoding UTF8 | Where-Object {$_ -match $match -and $_ -notmatch 'Cached local IPs|Raid Code|Authorization:|password|sessionid'} | ForEach-Object { $_ -replace '\b[0-9a-f]{24}\b','[id]' -replace '\b(?:\d{1,3}\.){3}\d{1,3}\b','[ip]' }); if ($lines.Count -eq 0) {throw 'No matching lines in this run.'}; Set-Content -LiteralPath $env:TDOUT -Value $lines -Encoding UTF8; Write-Host ('Found ' + $lines.Count + ' lines.')"
if errorlevel 1 goto failed
echo Saved "%TDOUT%"
echo Review before sharing. Only local files were used.
pause
popd
exit /b 0
:failed
echo Could not collect the log. Check LogOutput.log manually.
pause
popd
exit /b 1
