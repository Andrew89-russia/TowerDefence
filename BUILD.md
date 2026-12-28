# Build and test · 2.0.0

Use PowerShell, .NET SDK 10 and a local SPT 5.0.0 installation. Launch SPT once to generate the BepInEx interop assemblies. Run commands at the repository root. Set SPT_ROOT to your game directory.

The unified build embeds the experimental adapter in TowerDefence.dll. Compilation needs a local copy of Fika.Core.dll 3.0.0. You can extract the DLL from the official client archive without installing Fika. Solo players do not need Fika.

~~~powershell
$env:SPT_ROOT = Read-Host "SPT 5.0.0 root"
$env:FikaDll = Read-Host "Full path to Fika.Core.dll"
./Build.ps1
dotnet run --project Checks -c Release -- "$env:SPT_ROOT/SPT_Runtime/SPT_Data/database/templates/items.json"
dotnet run --project FikaChecks -c Release
~~~

Copy dist/public/BepInEx into the game directory. Do not distribute intermediate build files from bin or obj. Use ./Build.ps1 -Developer only for development. It produces dist/dev with the developer menu and testing unlock.
## Manual verification

- Start solo without Fika. Confirm the menu shows 2.0.0. Cancel insurance and verify an ordinary raid remains unaffected.
- Check both Customs zones, wave controls, shop, drops, post-victory purchases and F11 extraction.
- With Fika, start one host and one guest using matching settings. Confirm both spawns, boundary, HUD, shared rewards, supplies and allied AI. Verify guest extraction before host extraction and both saved profiles.

The packet checks exercise serialization with the real Fika library. A live co-op raid is still required.

