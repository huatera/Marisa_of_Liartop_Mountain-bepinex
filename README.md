# Marisa of Liartop Mountain — BepInEx plugins

Source repository for three BepInEx 6 IL2CPP plugins: `LiartopPerformanceMod`, `LevelDiagMod`, and `SceneViewerMod`.

## Build requirements

- Windows and .NET 6 SDK
- BepInEx 6 IL2CPP references matching the target game
- Unity/IL2CPP reference assemblies required by each project

Reference DLLs are intentionally **not included**. In particular, this repository does not distribute the game's `Assembly-CSharp.dll`, decompiled game assemblies, Unity binaries, or BepInEx binaries. To build locally, obtain the appropriate reference assemblies from your own installed game/BepInEx environment and place them under each project's ignored `Libs/` directory, using the filenames referenced by its `.csproj`.

Build a plugin from its directory, for example:

```powershell
dotnet build .\LiartopPerformanceMod.csproj -c Release
```

`LiartopPerformanceMod/pack-release.ps1` packages the performance plugin after a successful build.

## Plugins

- **LiartopPerformanceMod** — runtime performance settings and F1 menu.
- **LevelDiagMod** — diagnostic/debug console and related utilities.
- **SceneViewerMod** — runtime scene browser.

Use these plugins only with a game installation and BepInEx setup you are authorized to modify. Back up saves and configuration before testing.
