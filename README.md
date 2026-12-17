# Tower Defence 1.1.2 · 023037

[По-русски](README_RU.md) · [Installation](INSTALL.txt) · [Test plan](docs/TESTS.md) · [MIT](LICENSE)

Defend the Customs hangar as a PMC in SPT 4.1.6. Choose one of five difficulties, start waves with F10 and extract manually with F11 after victory. Hard and Very Hard have a five-minute limit between waves. A hidden challenge can be unlocked.

![Customs hangar defence zone](Assets/Maps/HangarPlan.jpg)

## Install

Download **023037-TowerDefence-1.1.2.zip** from [GitHub Releases](https://github.com/Andrew89-russia/TowerDefence/releases). GitHub's automatic source download does not contain compiled plugins. Back up your profile first. The interface uses Russian when the game is set to Russian and English for other languages. After choosing a difficulty, use the standard insurance screen to continue or cancel.

| Setup | Copy into the SPT root beside EscapeFromTarkov.exe |
| --- | --- |
| Solo without Fika | The top-level BepInEx folder only |
| Experimental Fika | First the top-level BepInEx folder, then the BepInEx folder inside Optional-Fika |

Fika itself is a separate dependency for co-op. The adapter requires Fika.Core 2.4.6.x and the main plugin. When Fika is loaded without the adapter, the mode blocks launch. Solo has been playtested by the author. A session with a joining player has not been verified. 

## Build on Windows

Open TowerDefence.sln in Visual Studio with a .NET SDK supporting C# 10 and netstandard2.1. Set GameRoot in Directory.Build.props to your SPT installation. Select Release and build TowerDefence only for solo, or both projects with Fika.Core 2.4.6 installed for co-op. Copy the resulting DLLs from each project bin/Release/netstandard2.1 and the Assets folder manually. No game libraries are distributed.

## Local and network data

Unlock records are stored in Progress. The solo build uses the installed SPT session. No separate Tower Defence server is required.

In a TD co-op lobby, the guest asks the host for state using a lobby-derived key and token. Replies include the key, token, sequence, seat, difficulty, phase, wave index, totals, remaining enemies and timer. Secret wave details are masked. The host controls waves. To avoid this exchange use solo SPT without Fika.

Report versions, role, steps, difficulty, wave, expected and actual behaviour. Redact network addresses, identifiers and session data from logs. Do not attach profiles or game files.
