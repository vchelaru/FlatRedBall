---
name: glue-synced-projects
description: Glue synced projects, a second platform csproj (web, Android, iOS) that mirrors the main project's code and content. Triggers: SyncedProjects, SyncTo, ProjectSyncer, SyncedProjectLogic, AddSyncedProject, CreateNewSyncedProject, KniWebProject, ProjectsToExcludeFrom.
---

# Glue Synced Projects

A synced project is a separate platform `.csproj` (usually Kni web) listed in the `.gluj`'s
`SyncedProjects`. Glue links the main project's `.cs` files and content into it, so one codebase
builds for several platforms. Which `ProjectBase` subclass a synced csproj becomes is decided by
`ProjectCreator` (see `glue-project-types`).

## File map

| File | Purpose |
| --- | --- |
| `Glue/VSHelpers/Projects/VisualStudioProject.cs` | `SyncTo` and `AddCodeBuildItems`: the per-save mirror of code and content. |
| `Glue/Plugins/EmbeddedPlugins/SyncedProjects/SyncedProjectLogic.cs` | `IsContentFile` decides which content items get linked; `GetIfHandledByContentPipelinePlugin` skips files that become XNBs per platform. |
| `Glue/VSHelpers/ProjectSyncer.cs` | `UpdateSyncedProjectsInGlux` writes the in-memory list back to `GlueProjectSave.SyncedProjects`. |
| `Glue/IO/ProjectLoader.cs` | Loads the `.gluj` list (`AddSyncedProjectToProjectManager`) and syncs each once on open. |
| `Glue/Projects/NewProjectHelper.cs` | `CreateNewSyncedProject`: the "new synced project" menu path (NPC dialog); `AddCreatedSyncedProjectAsync` is everything after the dialog. |
| `GlueCli/Commands/AddSyncedProjectCommand.cs` | `add-synced-project`: the same creation headless, tested by `AddSyncedProjectCommandTests` (builds the web project). |
| `Glue/Plugins/ExportedImplementations/CommandInterfaces/ProjectCommands.cs` | `SaveProjectsImmediately` runs `SyncTo` on every save; `AddSyncedProject` registers a csproj. |
| `Glue/Plugins/EmbeddedPlugins/ProjectExclusionPlugin/ProjectMembershipManager.cs` | Per-project file exclusion (`ReferencedFileSave.ProjectsToExcludeFrom`, keyed by project `Name`). |
| `Templates/FlatRedBallWebTemplate/` | Source of the web template; the NPC downloads the published zip (`NpcWpfLib/Data/EmptyTemplates.cs`). |

## How a sync runs

`SyncTo` rebuilds the synced project's item lookups (`Load` reads the in-memory MSBuild project, not the
file), links every main-project `*.cs` item except `Program.cs`,
drops links to files under the main project's folder that no longer exist (`RemoveMissingLinkedFiles`),
links content under the main project's `ContentDirectory`, removes excluded files, then saves. Nothing
else is mirrored: `PackageReference`s are added separately (`AddNugetIfNotAddedWithReturn` loops the
synced projects), and `ProjectReference`s, `DefineConstants` and build targets are never copied.

## Landmines

- **Removal only follows deleted files.** A file taken out of the main csproj but left on disk stays
  linked in the synced project unless the removing code path edits synced projects itself (file delete in
  `GluxCommands` and element rename in `ElementCommands` do).
- **Exclusions are keyed by the synced project's `Name`** (its csproj file name). Renaming the synced
  csproj silently drops every `ProjectsToExcludeFrom` entry for it.
- **Code is linked with a path relative to the synced csproj** (`SaveAsRelativeSyncedProject`, the
  default unless the synced csproj sits in the main project's folder). Moving either project folder
  breaks every link. `ProjectLoader.ApplySyncedProjectPathMode` must run before a project's first sync: a
  file synced without it keeps the game's bare include, and later syncs treat it as present and never fix it.
- **Platform-only code compiles into the web build.** Desktop-only APIs (NAudio, file IO) in shared `.cs`
  files need `#if !WEB` guards; the web template defines `BLAZORGL;WEB`.
- **The web template targets the DesktopGL template's .NET** (`EnginePackagingTests` pins it). A game on a
  newer .NET, or one referencing its own newer library, needs the synced csproj's `TargetFramework` and a
  matching `Microsoft.AspNetCore.Components.WebAssembly` package group raised by hand.
- **SkiaGum has no KNI web build** (`Engines/SkiaGum` ships DesktopGL and FNA only), so a game that uses
  Skia runtimes (Svg, Lottie, Arc, RoundedRectangle) cannot build for web.

## Testing

`Tests/GlueUnitTests/GlueCli/ProjectCommandTests.cs` (`AddSyncedProject` helper) and
`Tests/GlueUnitTests/IO/CsprojReloadTests.cs` already load a synced project headlessly; start there
rather than building a new fixture. `AddSyncedProject(..., withoutItems: true)` gives a synced project that
sync fills with links, like one made from a template. `SyncedProjects/SyncContentExclusionTests.cs`
loads one in-process and calls `SyncContentFromTo` directly.
