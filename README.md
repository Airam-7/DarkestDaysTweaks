# Darkest Days Tweaks 0.1.9

Customize survival settings, revisit cleared locations and manage local saves in **Into the Dead: Our Darkest Days** on Windows x64.

| **Darkest Days Tweaks · 0.1.9** | **MelonLoader fix · Unity 6000.6.10f1** |
| :---: | :---: |
| [**Open the mod release**](https://github.com/Airam-7/DarkestDaysTweaks/releases/tag/v0.1.9) | [**Download the fix ZIP**](https://github.com/Airam-7/DarkestDaysTweaks/releases/download/v0.1.9/MelonLoader-Compatibility-Fix-Unity-6000.6.10f1.zip) |
| [Mod installation](#install-the-mod) · [Changelog](CHANGELOG.md) | [**Fix installation instructions**](compatibility/README.md#installation) |

## Install the mod

1. Close the game. For a fresh installation, follow the [MelonLoader fix instructions](compatibility/README.md#installation) first. If the current fix is already working, skip that step.
2. Open the [0.1.9 release](https://github.com/Airam-7/DarkestDaysTweaks/releases/tag/v0.1.9) and extract **DarkestDaysTweaks-0.1.9.zip** beside `IntoTheDeadOurDarkestDays.exe`. Replace the previous `Mods/DarkestDaysTweaks.dll` and keep a single copy.
3. Launch through Steam. Open settings with **F6** or **L3+R3**. Pause before making changes and select **Apply and save**. Settings are stored in `UserData/DarkestDaysTweaks.txt`.

Gameplay modifiers start at vanilla values. [Behavior and limits](docs/VALIDATION.md)

## Mod features

- **Survivor inventory slots** sets a minimum backpack capacity of up to **100 total slots** per survivor. Choose **1** for vanilla capacity. Use **Apply and save** to resize during play. Lowering the limit keeps occupied slots accessible.
- Survivor experience gain multiplier, from 1 to 10. It applies to XP earned after saving the setting.
- Inventory stack size multiplier, from 1 to 1,000.
- Separate melee and firearm durability multipliers, from 1 to 1,000,000.
- Independent silent walking and silent running ON/OFF switches for footstep detection; audible footsteps are unchanged.
- Location loot quantity (up to ×5), scavenging range (up to ×3), food shelf life (up to ×5) and visual detection grace (up to +2 seconds).
- Separate recovery sliders for item healing, food satiety and morale. Deferred item healing follows the game's phase timing and cancellation rules.
- Notification volume slider for popup sounds, adjustable from 0 to 100%.
- Open settings with F6 or L3+R3 even when the on-screen button is hidden. Use the arrows or D-pad/left stick to navigate or adjust, Enter or A / Cross to select, and Esc or B / Circle to close. Click a numeric field to type an exact value.
- The panel scales to fit the screen. Background opacity, text size and window size are adjustable. **Restore settings** applies the defaults.

On the map, choose **Adjust supplies** to set Base Resources, Weapons, Medical and Food from 0 to 3 for the selected location. Previously scavenged containers can be refilled. At a shelter, open the **Scavenge** tab to access this control.

Version **0.1.9** uses English interface text and settings comments. Fresh installations default to vanilla gameplay.

### Updating an earlier 0.1.9 installation

If your slider stops at 32, download the [updated 0.1.9 ZIP](https://github.com/Airam-7/DarkestDaysTweaks/releases/download/v0.1.9/DarkestDaysTweaks-0.1.9.zip) and replace `Mods/DarkestDaysTweaks.dll` while the game is closed. Your existing settings are preserved. A working MelonLoader setup needs no changes.

The mod now reads existing settings without rewriting them at startup. If the file is temporarily inaccessible, gameplay modifiers still initialize and the mod retries reading the file when it becomes available. If saving fails, close any editor locking the file and select **Apply and save** again.

## Respawn zombies

On the **Scavenge** tab, select a location you have visited and cleared. Click **Respawn zombies** or press **R3** and choose the action with the D-pad or left stick. Confirm with A / Cross or cancel with B / Circle. Visit the location in the same session. The skull display is a preview. The actual population is prepared when the expedition loads.

The mod first tries to restore matching local spawns. Supported Grabber, Fast and Screamer variants require a matching living record from an earlier save. When the original plan is unavailable and the layout is eligible, the game can generate a replacement population at its native difficulty. There is no level selector. The mod skips uncertain records, global NPCs, dialogue actors and reserved event points. Some locations cannot be repopulated. Your current shelter is protected.

**Save History and Zombie History** index compatible local saves, available Steam save files and mod backups under `UserData/DarkestDaysTweaks.History/v1/`. These are local indexes, separate from your playable backups. They cannot recover a prior state that was never saved or is no longer available.

## Saved games and local backups

Open **Saved games** from the mod menu to browse up to five compatible game saves and their five most recent captured phases. The game can load current saves and restore phases from the main menu or during a run. Confirming a phase restore in this view backs up and replaces the selected native slot.

Choose **Back up last game save** to create or update that campaign's manual copy. **Local backups** shows the first captured save, the latest five phases and the manual copy for each archived campaign. For existing campaigns, the first captured save is the earliest copy available to the mod. Files are stored under `UserData/DarkestDaysTweaks.Backups/Local/` in the game folder.

**Load local copy** opens the selected archive in a free local game slot. This workflow was verified with Steam in offline mode and preserves existing saves. A free slot is required.

## Supported configuration

| Component | Tested version |
|---|---|
| Platform | Windows x64 / Steam |
| Steam game build | 27269893 |
| Unity | 6000.6.10f1 / metadata 108 |
| MelonLoader | 0.7.3 Open-Beta x64 |
| Mod source | 0.1.9 |

Compatibility with other game builds, loader versions, platforms or other mods is not claimed.

## Build the mod

Use a .NET SDK that supports targeting `net6.0`, official MelonLoader, the compatibility files, and IL2CPP references generated from your own installed copy of the game:

```powershell
dotnet build DarkestDaysTweaks.csproj -c Release -p:GameDir="YOUR_GAME_FOLDER"
```

The existing Visual Studio solution opens the same project. Build output goes to `bin/Release/net6.0`; it is ignored by Git. No game assemblies or generated references are supplied.

## Compatibility and credits

[Why the loader stopped working and how automatic setup works](docs/MELONLOADER.md)

The [compatibility package](compatibility/README.md) uses an automatic generator module and upstream runtime libraries. See [third-party notices and corresponding source](THIRD-PARTY-NOTICES.txt) and [licenses](licenses). This project is independent of PikPok and the loader developers. No game files or generated game assemblies are distributed.

The original mod source is provided for review and reproducibility. No new open-source license is granted for Airam's original mod by this README. Third-party components retain their own licenses.
