---
name: naudio-plugin
description: Glue NAudio plugin — embedded NAudio_Song/LoopStream and the NAudio packages it adds to games. Triggers: NAudioPlugin, NAudio_Song, LoopStream, NAudioPackageManager, NAudio Song (.mp3), NAudio 3.
---

# NAudio Plugin

`FRBDK/Glue/NAudioPlugin` lets a game play mp3 songs through NAudio (gapless looping, which MonoGame's
`Song` lacks). On every glux load that has an NAudio file, and on property changes to one, it copies
`Embedded/*.cs` into the game's `NAudio/` folder and adds NuGet packages.

| File | Purpose |
|---|---|
| `MainNAudioPlugin.cs` | `HandleEmbedNAudioFiles`: embeds the files, removes/adds packages |
| `Managers/NAudioPackageManager.cs` | Which packages a game gets; removing the old NAudio 2 meta-package |
| `Managers/AssetTypeInfoManager.cs` | The `NAudio Song (.mp3)` ATI and its load/play codegen |
| `Embedded/NAudio_Song.Generated.cs` | Runtime song: reader, `LoopStream`, output device |
| `Tests/GlueUnitTests/NAudioPlugin/NAudioSongTests.cs` | Roslyn `#if` checks of the embedded file, package lists |

## Two NAudio versions, chosen by TargetFramework

- **net9.0 or newer: NAudio 3.** Packages: `NAudio.Core`, `NAudio.WinMM`, `NAudio.MacOS` (preview only),
  `NAudio.Alsa`, `NLayer.NAudioSupport`. Plays on Windows, macOS and Linux.
- **Older: NAudio 2.1** meta-package `NAudio`, Windows only.

The plugin reads each project's own `VisualStudioProject.DotNetVersion` (main and synced projects can
differ), and gives `KniWebProject`s nothing because `NAudio_Song` is `#if !WEB`. The embedded file branches on the compiler's own
`NET9_0_OR_GREATER`, so packages and code can't disagree. No gluj version is involved. A game opts in by
retargeting to net9.0 and reopening Glue, which removes the NAudio 2 meta-package (it pulls NAudio.Core 2
types in beside Core 3) and adds the 3.x set.

NAudio 3 per OS in `NAudio_Song`:

| OS | Device | MP3 reader |
|---|---|---|
| Windows | `WaveOut` (NAudio 3 renamed `WaveOutEvent`; the old name is obsolete) | `Mp3FileReaderBase` + `AcmMp3FrameDecompressor` |
| macOS | `CoreAudioPlayer` | `ExtendedAudioFileReaderFromURL` (Apple decoder) |
| Linux | `AlsaOut` | `Mp3FileReaderBase` + NLayer `Mp3FrameDecompressor` (managed) |

## Rules and landmines

- **Players never install anything.** Every decoder and device must work from what ships with the game
  plus what the OS (or the Steam Linux Runtime) already has. That rules out `NAudio.SoundFile`: it
  P/Invokes a system libsndfile, and the one in the Steam sniper runtime is 1.0.x, which can't decode
  mp3 (needs 1.1+). Sniper does ship `libasound2`, which `AlsaOut` needs.
- `AudioFileReader` lives in the `NAudio` meta-package, not `NAudio.Core`/`WinMM`, so the NAudio 3 branch
  can't use it. Volume therefore comes from a `VolumeSampleProvider` instead of `reader.Volume`.
- `AlsaOut` has no `IWavePosition`; `Position` falls back to the reader's time there.
- Seek in the reader's own format: the device plays float while the Windows reader decodes 16-bit PCM.
- Don't switch back to `ProjectCommands.AddNugetIfNotAdded`: it copies the main project's packages to
  every synced project, and it never upgrades an existing reference.
- macOS and Linux playback can only be checked on those machines; the Windows build compiles every branch.
