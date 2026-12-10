# Why the Unity 6000.6.10f1 loader fix changed

[Installation and download](../compatibility/README.md#installation) · [Generator source](../compatibility/src/Generator.cs)

## What stopped working

After the Steam update, some configurations closed during startup. Others reached the menu without Darkest Days Tweaks. The previous fix targeted Unity 6000.5.11f1 and IL2CPP metadata 107. Steam build 27269893 uses Unity 6000.6.10f1 and metadata 108.

MelonLoader must prepare managed references for this game's native code before it can load mods that depend on those references. A successful game launch alone does not establish that this stage succeeded. The [0.7.3 loader entry point](https://github.com/LavaGang/MelonLoader/blob/v0.7.3/MelonLoader/InternalUtils/Il2CppAssemblyGenerator.cs) loads a generator module and calls its Run method. The [original generation pipeline](https://github.com/LavaGang/MelonLoader/blob/v0.7.3/Dependencies/Il2CppAssemblyGenerator/Core.cs) reads the game, generates wrappers and installs them locally.

## Evidence and limits

Comparing the previous local references with fresh references from the updated game revealed changed native method tokens. These identifiers tell a generated wrapper which method to resolve.

| Example | Previous token | Current token |
| --- | ---: | ---: |
| LocationsManager.MoveShelter | 100665358 | 100665445 |
| StateGainedScreen.StateChange | 100664455 | 100664480 |
| NonPlayableCharacterManager.SpawnNonPlayableCharacters | 100669083 | 100669310 |

Old references were therefore unsuitable for the new game. Another reproducible failure was the naming convention. Running the new generator without the loader's prefix rules produced DRS.Model.dll where the mod requires Il2CppDRS.Model.dll. The correct output depends on both the metadata reader and the wrapper generation settings.

A repeat run of the previous Cpp2IL build (PR 629) successfully read metadata 108 and produced intermediate assemblies. That rules out a blanket claim that this reader cannot parse 108. The available evidence does not isolate a single cause for every earlier startup crash. The separate notification-volume change in the mod addressed a gameplay issue after startup.

## Why Steam could open the game without the mod interface

A clean Steam launch reproduced a second, independent failure after generation. The log showed successful local generation and `1 Mod loaded.` followed by `No Support Module Loaded!`. The loader could discover the DLL but could not initialize the Unity callbacks the menu needs.

The [0.7.3 support module](https://github.com/LavaGang/MelonLoader/blob/v0.7.3/Dependencies/SupportModules/Il2Cpp/Main.cs) called the RuntimeConfiguration.UnityVersion setter with System.Version. The bundled Il2CppInterop 1.6 runtime accepts AssetRipper.Primitives.UnityVersion. The corrected Dependencies/SupportModules/Il2Cpp.dll passes UnityInformationHandler.EngineVersion directly in Main.Initialize. This is the only method whose instructions changed. The loader's original net6 generator and AsmResolver files stay in place.

On a second clean installation with this module added, Steam launched the game, MelonLoader reported `Support Module Loaded`, and the mod logged `READY`, `Update callback active` and `GUI callback active`. The F6 panel opened and closed. This comparison isolates the missing support module correction in the previous download.

## How automatic setup works

1. A game-specific replacement for `MelonLoader/Dependencies/Il2CppAssemblyGenerator/Il2CppAssemblyGenerator.dll` runs through MelonLoader's module interface. It checks Unity and the game metadata path.
2. The module compares SHA-256 hashes of GameAssembly.dll and global-metadata.dat with its local manifest. It checks required files and recorded file sizes. Unchanged, complete references are reused.
3. When rebuilding, it validates the Unity 6000.6.10 reference archive against a pinned SHA-256 and runs Cpp2IL PR 634 on the user's own files.
4. Il2CppInterop CLI 1.6.0-ci.1191 runs in a separate process with its own dependencies in the DDT subfolder. This keeps its AsmResolver and generator assemblies separate from MelonLoader's net6 copies. Opt-out prefixing preserves Unity and Assembly-CSharp names and adds Il2Cpp to the game references.
5. The module checks the generated set before switching directories. An existing reference folder is retained under previous-* inside the generator directory. The runtime uses updated Common, Runtime, HarmonySupport and TerraFX libraries. No game assemblies or user data are in the download.

## Verification

An isolated installation using official MelonLoader 0.7.3 files ran the module entry point with no generated cache. It downloaded and verified the Unity pack, generated 214 DLLs and two lookup databases, then reused them on the second invocation. The Game, Presentation and Model wrapper tables matched the working installation across 17,619 method entries. The clean Steam checks above exercise the additional support module and game menu.

## Rebuild

With a .NET SDK targeting net6.0 and official MelonLoader 0.7.3 installed, run this from the repository root.

```
dotnet build compatibility/src/Il2CppAssemblyGenerator.csproj -c Release -p:GameDir="YOUR_GAME_FOLDER"
```

The assembly goes in `compatibility/files/MelonLoader/Dependencies/Il2CppAssemblyGenerator/`. Package only the MelonLoader folder under compatibility/files. Third-party notices and license texts are embedded in the module and available in the [repository](../THIRD-PARTY-NOTICES.txt). Use the [file hashes](../compatibility/SHA256SUMS.txt) to check distributed dependencies.
