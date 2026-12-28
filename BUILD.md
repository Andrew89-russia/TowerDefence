# Build and test · 2.0.0

Use PowerShell, .NET SDK 10 and a local SPT 5.0.0 installation. Launch SPT once to generate the BepInEx interop assemblies. Run commands at the repository root. Set SPT_ROOT to your game directory.

~~~powershell
$env:SPT_ROOT = Read-Host "SPT 5.0.0 root"
dotnet build Client -c Release -p:PublicRelease=true -warnaserror
dotnet run --project Checks -c Release -- "$env:SPT_ROOT/SPT_Runtime/SPT_Data/database/templates/items.json"
~~~

Copy TowerDefence.dll and Assets from Client/bin/Release/net10.0 into BepInEx/plugins/TowerDefence. PublicRelease=true excludes the developer menu and testing unlock. Omit it only for development.

## Optional Fika 3.0.0 adapter · Experimental

Use the client Fika.Core.dll from your own Fika 3.0.0 installation. The server assembly is a separate dependency of the running server.

~~~powershell
$env:FikaDll = Join-Path $env:SPT_ROOT "BepInEx/plugins/Fika/Fika.Core.dll"
dotnet build Fika -c Release -p:PublicRelease=true -warnaserror
dotnet run --project FikaChecks -c Release
~~~

Copy only TowerDefence.Fika.dll from Fika/bin/Release/net10.0 next to TowerDefence.dll on each client. Keep the adapter under Optional-Fika/BepInEx/plugins/TowerDefence when packaging. Leave all game and Fika dependencies out of the archive.

## Manual verification

- Start solo without Fika. Confirm the menu shows 2.0.0. Cancel insurance and verify an ordinary raid remains unaffected.
- Check both Customs zones, wave controls, shop, drops, post-victory purchases and F11 extraction.
- With Fika, start one host and one guest using matching settings. Confirm both spawns, boundary, HUD, shared rewards, supplies and allied AI. Verify guest extraction before host extraction and both saved profiles.

The packet checks exercise serialization with the real Fika library. A live co-op raid is still required.
