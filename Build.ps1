param([switch]$Developer)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $public=(!$Developer).ToString().ToLowerInvariant()
    $flags=@('-c','Release','-warnaserror',"-p:PublicRelease=$public",'-p:DebugType=None','-p:GenerateDependencyFile=false')
    if(!(Test-Path "$env:SPT_ROOT/BepInEx/interop/Assembly-CSharp.dll")){throw "Set SPT_ROOT to your SPT installation"}
    if(!$env:FikaDll){$env:FikaDll=Join-Path $env:SPT_ROOT 'BepInEx/plugins/Fika/Fika.Core.dll'}
    if(!(Test-Path $env:FikaDll)){throw "Set FikaDll to the path of Fika.Core.dll (3.0.0)"}
    if([Reflection.AssemblyName]::GetAssemblyName($env:FikaDll).Version.Major -ne 3){throw "Fika 3 required for compilation"}
    dotnet build Fika @flags --source "$PSScriptRoot/Fika"
    if($LASTEXITCODE){throw "Adapter build failed"}
    $payload=(Resolve-Path 'Fika/bin/Release/net10.0/TowerDefence.Fika.dll').Path
    $dest=if($Developer){'dist/dev/BepInEx/plugins/TowerDefence'}else{'dist/public/BepInEx/plugins/TowerDefence'}
    dotnet build Client @flags --no-restore "-p:FikaPayload=$payload" -o $dest
    if($LASTEXITCODE){throw "Bundle build failed"}
    if((Get-ChildItem $dest -Recurse -Filter *.dll).Count -ne 1){throw "Unexpected DLLs in output"}
}
finally { Pop-Location }
