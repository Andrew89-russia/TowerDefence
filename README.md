# Tower Defence · 023037

[По-русски](README_RU.md) · [Installation](INSTALL.txt) · [Test plan](docs/TESTS.md) · [MIT](LICENSE)

Defend the Customs hangar as a PMC in SPT 4.1.6. Choose one of five difficulties, start waves with F10 and extract manually with F11 after victory. Hard and Very Hard have a five-minute limit between waves. A hidden challenge can be unlocked.

![Hangar perimeter and spawn points](Assets/Maps/HangarPlan.jpg)

## Install

Use the built **023037-TowerDefence-1.1.1.zip**. GitHub's automatic source download does not contain compiled plugins. Back up your profile first. The interface is Russian.

| Setup | Copy into the SPT root beside EscapeFromTarkov.exe |
| --- | --- |
| Solo without Fika | The top-level BepInEx folder only |
| Experimental Fika | First the top-level BepInEx folder, then the BepInEx folder inside Optional-Fika |

Fika itself is a separate dependency for co-op. The adapter requires Fika.Core 2.4.6.x and the main plugin. When Fika is loaded without the adapter, the mode blocks launch. Solo has been playtested by the author. A session with a joining player has not been verified. See [Fika testing](FIKA_TEST_RU.txt).

## Build on Windows

Use a .NET SDK supporting C# 10 and netstandard2.1, for example SDK 10. Run one of these commands with your own installation path. Both read local references and leave the game directory unchanged.

    Build.cmd "D:\SPT-with-Fika"
    Build-Solo.cmd "D:\SPT"

Build.cmd builds both projects and creates the combined ZIP in dist. Build-Solo.cmd builds only the core and creates a separate developer test archive ending in -Solo.zip. Each build writes SHA-256 checksums outside the ZIP. Run python verify.py from the repository root to check sources and any generated packages.

## Local and network data

Unlock records are stored in Progress. The solo build uses the installed SPT session. No separate Tower Defence server is required.

In a TD co-op lobby, the guest asks the host for state using a lobby-derived key and token. Replies include the key, token, sequence, seat, difficulty, phase, wave index, totals, remaining enemies and timer. Secret wave details are masked. The host controls waves. To avoid this exchange use solo SPT without Fika.

Report versions, role, steps, difficulty, wave, expected and actual behaviour. Redact network addresses, identifiers and session data from logs. Do not attach profiles or game files.
