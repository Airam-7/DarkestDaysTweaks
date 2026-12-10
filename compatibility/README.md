# MelonLoader fix for Unity 6000.6.10f1

[**Download the fix ZIP**](https://github.com/Airam-7/DarkestDaysTweaks/releases/download/v0.1.9/MelonLoader-Compatibility-Fix-Unity-6000.6.10f1.zip) · [**Mod release**](https://github.com/Airam-7/DarkestDaysTweaks/releases/tag/v0.1.9) · [Technical explanation](../docs/MELONLOADER.md)

For **Into the Dead: Our Darkest Days**, Steam build 27269893, Windows x64. The ZIP opens directly to one folder, **MelonLoader**. No commands or separate installer are required.

## Installation

1. Close the game and back up your saves and existing loader folder. Install [.NET 6 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/6.0) and [official MelonLoader 0.7.3 x64](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3). If you previously replaced AsmResolver or the generator libraries in `MelonLoader/net6`, restore the official loader files first.
2. Open the [fix ZIP](https://github.com/Airam-7/DarkestDaysTweaks/releases/download/v0.1.9/MelonLoader-Compatibility-Fix-Unity-6000.6.10f1.zip). Copy **MelonLoader** to the folder containing **IntoTheDeadOurDarkestDays.exe**. Merge the folders and replace the matching files.
3. Extract **DarkestDaysTweaks-0.1.9.zip** from the [mod release](https://github.com/Airam-7/DarkestDaysTweaks/releases/tag/v0.1.9) into the same folder. Start the game through Steam. The first launch needs internet access, free disk space and several minutes. Wait for the menu, then press **F6** or **L3+R3**.

```text
IntoTheDeadOurDarkestDays.exe
MelonLoader/
    Dependencies/Il2CppAssemblyGenerator/
    net6/
Mods/
    DarkestDaysTweaks.dll
```

If the current game and mod already work, you can keep your existing setup. Updating only the mod requires replacing its DLL. An old download that opens to a wrapper folder is superseded by the ZIP linked above.

## Troubleshooting

- **Log says “No Support Module Loaded!”** — Download the current fix again and merge the entire MelonLoader folder, including `Dependencies/SupportModules/Il2Cpp.dll`. The older download could recognize the mod DLL without starting its menu.
- **No mod menu** — Check for accidentally nested folders such as `MelonLoader/MelonLoader`. Look for `Darkest Days Tweaks v0.1.9` in `MelonLoader/Latest.log`.
- **First launch stops** — Look for `Compatibility setup failed` in that log. Confirm the Unity version, .NET 6 x64 installation, write access and access to GitHub. Retry after fixing the reported issue.
- **Offline first launch** — On a connected PC download [Managed.zip](https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/download/6000.6.10/Managed.zip). Copy it as `MelonLoader/Dependencies/Il2CppAssemblyGenerator/Managed-6000.6.10.zip`. The module checks its SHA-256 before use.
- **Rebuild local references** — Close the game and move `DDT.generated` out of `MelonLoader/Dependencies/Il2CppAssemblyGenerator`. Launch again. Keep previous references until startup succeeds.
- **Remove the fix** — Close the game and restore the loader folder you backed up. Alternatively, move the modified loader folder aside and reinstall official MelonLoader into a clean folder. Preserve your Mods and UserData. A subsequent game update may require a different fix.

[Technical details](../docs/MELONLOADER.md) · [Checksums](SHA256SUMS.txt) · [Sources and licenses](../THIRD-PARTY-NOTICES.txt)
