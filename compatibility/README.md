# MelonLoader compatibility for Unity 6000.6.10f1

For Into the Dead: Our Darkest Days on Steam, Windows x64, game build 27269893, metadata 108. The fix is separate from Darkest Days Tweaks. It contains no game assemblies, saves, mod DLL or complete MelonLoader installation.

## Install

1. Close the game. Keep a copy of your saves and any existing loader folder. Install .NET 6 Desktop Runtime x64 and [official MelonLoader 0.7.3 x64](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3). If you previously replaced the loader generator or AsmResolver files, restore the official files first.
2. Download [the compatibility ZIP](https://github.com/Airam-7/DarkestDaysTweaks/releases/download/v0.1.9/MelonLoader-Compatibility-Fix-Unity-6000.6.10f1.zip). Extract **DDT-Compatibility** beside **IntoTheDeadOurDarkestDays.exe**. Keep its contents together. Do not copy the Generator folder into MelonLoader.
3. Right-click **Install.ps1** inside DDT-Compatibility and choose **Run with PowerShell**, or open PowerShell there and run `.\Install.ps1`. Use a writable game folder. Allow several minutes and a few GB of temporary space. The script downloads the [Unity reference pack](https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/download/6000.6.10/Managed.zip) and verifies its SHA-256. For offline use, download that file separately and run `.\Install.ps1 -UnityZip "C:\Downloads\Managed.zip"`.
4. Wait for **Compatibility files installed**. Extract [the mod ZIP](https://github.com/Airam-7/DarkestDaysTweaks/releases/download/v0.1.9/DarkestDaysTweaks-0.1.9.zip) into the game folder and start via Steam. Check MelonLoader/Latest.log for Darkest Days Tweaks v0.1.9.

A working installation on this build needs only the new mod DLL. For a source checkout, run `.\compatibility\Install.ps1 -GameDir "YOUR_GAME_FOLDER"` from the repository root.

## What changes

The script verifies the package, checks the Unity version and generates references from your own installation. Cpp2IL reads metadata 108. The separate Il2CppInterop CLI generates the local assemblies with the prefixes the mod expects. The script installs three updated interop libraries, TerraFX, Cpp2IL, the Unity dependencies, the generated references and a local generator configuration. MelonLoader keeps its original generator and AsmResolver libraries. The configuration records the local GameAssembly hash and the loader's expected version labels.

## Recovery

If generation fails, read the first error in PowerShell. The installer stages the output before changing the loader. During installation, replaced items are moved under the new DDT-Backup-* folder in the game directory, inside Previous. To undo the fix, close the game, move the installed replacements aside and restore the corresponding paths from Previous. For a clean reset, reinstall the official loader in a fresh loader folder. Keep Mods and UserData backed up. After a successful launch, you may remove the installer folder and archive the backup outside the game.

The Unity fix is unofficial and specific to this build. A game or loader update can require new references. See THIRD-PARTY-NOTICES.txt for sources and licenses.
