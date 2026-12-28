# Tower Defence 2.0.0 · SPT 5.0.0

[Русский](README_RU.md) · [Installation](INSTALL.txt) · [Build and test](BUILD.md) · [Changes](CHANGELOG.md) · [SPT 4 branch](https://github.com/Andrew89-russia/TowerDefence/tree/main)

Defend the Hangar or Dormitories on Customs. Start each wave when you are ready, earn points for kills and streaks, and spend them on supplies, defenders or airdrops. After victory you can spend your remaining points before extracting.

| Component | Support |
| --- | --- |
| Solo | Base plugin for SPT 5.0.0 |
| Fika | **Experimental** · built-in adapter for Fika Client and Server 3.0.0 |

## Install

Use the packaged 2.0.0 archive or [build from source](BUILD.md). Back up your profile and preserve the Progress folder when updating. Merge the top-level BepInEx folder into your SPT installation. Keep TowerDefence.dll and Assets together. Remove the old TowerDefence.Fika.dll. The built-in adapter activates automatically when Fika 3 loads. Solo play needs no Fika installation.

## Play

Choose **Tower Defence** in the main menu, select Customs, then choose a zone and difficulty. Five difficulties are available initially. Complete Very Hard to unlock the sixth.

| Control | Action |
| --- | --- |
| F10 | Start the next wave |
| Num 5 or F6 | Open the shop between waves or after victory |
| Num 4 / 6 · Num 8 / 2 | Change tab · select row |
| Num 5 or keypad Enter | Confirm purchase |
| Num 0 or F6 | Close the shop |
| F11 | Extract after victory |

Breaks are untimed within the two-hour raid. The last five enemies are marked at three-second intervals. Some bots can get stuck at Dormitories. Unrecoverable bots can be removed without a reward.

## Fika · Experimental

All players need the same mod version, zone and difficulty. The host starts waves and manages purchases. Guests extract first. Live co-op testing is pending, especially supply crates, airdrops, allies and extraction. Use test profiles. See [Fika setup and limitations](FIKA.txt).

For bug reports, include the zone, difficulty, wave, versions and relevant log entries. Remove personal data before posting.

[MIT license](LICENSE) · [Credits](CREDITS.txt)

