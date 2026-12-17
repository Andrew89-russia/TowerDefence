# Draft listing · optional Fika adapter

| Field | Value |
|---|---|
| Name | 023037-TowerDefence |
| Author | 023037 |
| GUID | andrew.towerdefence |
| Version | 1.1.2 |
| Target | SPT 4.1.6 |
| Fika | Unknown — experimental adapter |
| Interface | Russian / English |
| Dependencies | SPT 4.1.6, optional Fika.Core 2.4.6 and Fika Server 2.4.2 |
| Download | 023037-TowerDefence-1.1.2.zip |

## Short description

Defend the Customs hangar against waves of Scavs, PMCs, raiders and bosses. Choose your difficulty, manage the time between waves and decide when to extract after victory.

## Description

Tower Defence adds a separate PMC mode to the main menu. The first playable area is the hangar on Customs. Stay inside the marked perimeter and clear each wave. Standard AI spawns and random map loot are disabled in this mode. Equipment and loot carried out of the raid can affect your SPT profile.

Five standard difficulties are available, plus a hidden challenge. Press F10 to begin a wave. The first three difficulties let you prepare at your own pace. The two highest standard difficulties start the next wave automatically after five minutes if you have not started it earlier. Victory leaves you in the raid until you choose to extract with F11 or the on-screen button.

## Installation

1. Back up your profile with the game and server closed. Use SPT 4.1.6.
2. Copy the top-level BepInEx folder next to EscapeFromTarkov.exe. Check that BepInEx/plugins/TowerDefence contains TowerDefence.dll and Assets.
3. For Fika only, merge Optional-Fika/BepInEx into the same SPT root. Both DLLs must be in the same plugin folder. Fika itself is a separate installation.
4. Select TOWER DEFENCE → НОВАЯ ИГРА (New game) → ТАМОЖНЯ (Customs) → ДАЛЕЕ (Next) → АНГАР (Hangar) → ДАЛЕЕ. Choose your difficulty.

The UI supports Russian and English. The optional Fika adapter is experimental. Use it on all participating systems. A Fika installation without the adapter blocks TD launch. Co-op with a joining player has not been verified.

To uninstall, close the game and remove BepInEx/plugins/TowerDefence. Keep a backup of Progress to retain unlocks.

[Source code](https://github.com/Andrew89-russia/TowerDefence) · MIT
