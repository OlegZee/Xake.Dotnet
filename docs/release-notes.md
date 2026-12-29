# Release notes

`Xake.Dotnet` (both assemblies, `Xake.Dotnet` and `Xake.Hermetic.Dotnet`). The history before
4.0, when the .NET tasks shipped inside the `Xake` package (up to 3.15) and the hermetic part
was the package `Xake.Hermetic.Dotnet` (up to 0.10.0), is in
[Xake's release notes](https://github.com/OlegZee/Xake/blob/master/docs/release-notes.md) and,
for the hermetic part, in [docs/hermetic/history.md](hermetic/history.md).

## 5.3.0 (2026-12-29)

`Solution`, new in 5.2.0, says where files are in plain paths, and one rule makes the files of all solutions of a script. **It breaks scripts that
have a `Solution`**, and nothing else: that API was three days old. The engine range is unchanged, `Xake [5.0.0, 6.0)`.

### `Solution`: paths that read as paths

**A script with a `Solution` of 5.2.0 changes**; it does not compile until it does. Locks and scripts without a `Solution` stay as they are.
The reference: [hermetic/lock.md](hermetic/lock.md#a-solution-solution).

| 5.2.0 | Now |
|---|---|
| `Locks = "locks/(project:*)/(configuration:*).json"` | `Lock = "locks/$(project)/$(configuration).json"` |
| `Outputs = "out/(configuration:*)/(framework:*)/(project:*)"` | `Output = "out/$(configuration)/$(framework)/$(project)"` |
| `Runs = "run/..."`, `RunMode` | `Publish = "publish/..."`, `PublishMode`; the default folder is `publish/`, delete the old `run/` |
| `Projects = !! "a" + !! "b" -- "c"` | `Projects = [ "a"; "b"; "!c" ]` |
| `(configuration:{Debug,Release})` | `Configurations = [ "Debug"; "Release" ]`, the default; name any other |
| `Solution.deploy` | `Solution.publish` |
| `rules (Solution.rules solution)`, `List.collect Solution.rules` | `rules (Solution.rules [ solution ])`, with all solutions of the script in the list |
| rules of your own over `solution.Outputs` with `Solution.compile`, `doc`, `satellite`, `runFolder` | none: the one rule serves all files; `Solution.make` for a file of its own |
| a satellite rule with `SatelliteInputs` | the field `Satellites = fun project culture -> recipe { return ... }` |
| `Solution.project solution` in a rule | not needed; `Satellites` gets the project |
| `Solution.projectOf`: `p.LockFile` | the same call, `p.Lock` |
| `Solution.paths`: `LockOf`, `OutOf`, `RunOf` | `Solution.importOptions` for an import, `Solution.project` for the files of a project, `Solution.path` outside a recipe |

- **`$(project)`, `$(configuration)`, `$(framework)`** in place of the groups of rule patterns. A wrong name, or a group left from 5.2.0, stops
  the script when it starts and says what to write.
- **One rule for the files of all solutions**, of all variants (brands, editions) too. The form the docs showed,
  `brands |> List.collect (solutionOf >> Solution.rules)`, made five rules for each.
- **`Solution.project solution "Release" "App"`, `Solution.projects`**: the lock and the folders of a project, so that a script needs no functions of its
  own; `let! info = p.Info` for its assembly, frameworks and folder. Only `Info` makes a target depend on a lock.
- `Projects` may start at a root of the settings: `$(Sibling)/src/*/*.csproj`.
- `check` warns of a lock whose project is gone.
- The log says `publish folder Release/net8.0/App: ...` where it said `run folder`, for `Locks.runFolder` too.

## 5.2.0 (2026-12-26)

A build from locks is described once, in a `Solution`, and its locks hold on a clean machine in more cases. The engine range is
unchanged, `Xake [5.0.0, 6.0)`.

### Before you update

Scripts compile and committed locks build as they are, with these exceptions:

- **A block with a source mask and a lock of 5.1 or older**, after a source file was added: the build now notices the file and
  stops, `the resolved compilation differs from the lock`. It used to leave the file out without a word. Update the lock
  once; it then holds the mask, and files come and go without it.
- **The first `update-locks` of described projects** changes their locks: they gain their inputs, and a package version
  that had stayed behind the description moves to it. From then on a changed description stops the build.
- **A new lock is not for an older `Xake.Dotnet`**: 5.1 does not match a lock with masks. Update the team and CI together.
- **An F# project without a version for `FSharp.Core`**: the next `update-locks` may stop and name a folder of the package
  folder to delete; the lock then changes once (below, "Fixes").
- A script that writes out a whole `Csc` or `Fsc` record adds `SourceMasks = None`.

### `Solution`: the projects and the layout, said once

- **`Solution`** replaces `lockOf`, `outOf` and the rules repeated in every script that builds from locks: the projects
  and three path patterns in a record, then `Solution.lock`, `check`, `build`, `deploy` and `rules`, each with the
  solution and a configuration ([hermetic/lock.md](hermetic/lock.md#a-solution-solution)). Project files and
  `xake.project.json` files are built by the same script. The functions it is made of stay.
- **A lock from a description goes stale like one from a project file.** `Locks.generate` records the description and the
  referenced locks (`Evaluation.Imports`), so `Locks.compile` fails when one changed and `Locks.check` finds it. A
  generated lock changes once at the next `update-locks`; an older one names no inputs and builds as before.
- **One output folder for all projects**: `(project:*)` may be left out of `Outputs`; the locks tell which project builds a
  file. Two projects with one file fail, naming both.
- **`Settings` is a recipe**, so roots, versions and compiler options may come from script variables. A script written for
  `5.2.0-preview.1` or `-preview.2` changes `Settings = x` to `Settings = recipe { return x }`.
- **`References`**: a solution whose projects reference those of another one.
- `Solution.project` tells a rule which project its target belongs to; with `compile`, `doc`, `satellite` and `runFolder` a
  script can replace one rule and keep the others. `RunMode` says how run folders are filled.
- `Solution.projectOf` tells which project built a file, by its name, for a step after the compile (obfuscation, signing);
  `Solution.paths` gives the layout as functions (`LockOf`, `OutOf`, `RunOf`) for an `Import.record` or packaging of the script's own.
- `check` and `build` stop when a lock was written for other `Outputs`, and say so.
- `Locks.compileFrom { LockFile; Framework; Settings }`: `Locks.compile` with its arguments by name.

### Warnings you can see

- Two warnings are now messages, `[MSG] warning: ...`, so the default console shows them: the lock depends on an SDK that
  `global.json` does not pin exactly, and the lock is stale (`LOCK_STALE=warn`). They went to the log file only.

### Source masks in the locks of `csc` and `fsc` blocks

- **`csc { src !!"src/*.cs"; lock }`, and `fsc` the same, record the mask**, as the lock of a project
  does, not the files it named that day. A file added, renamed or removed under it is compiled and
  leaves the lock alone; it used to make the lock stale. Another mask in the script is a drift.
- An F# description with a mask among its `sources` (`"*.fs"`) keeps it in the lock too, as a C# one did.
- Existing locks work as they did (compared by the files) until they are recorded again
  (`update-locks`): `Sources` then changes once. An older `Xake.Dotnet` does not match a lock with masks.
- **What is given up:** a new source file no longer shows in the lock's diff, and CI does not stop on it.
- `Sources` of `Csc` / `Fsc` stay the files that are compiled. The new member `Masks` gives the masks they
  stand for, `[]` once a script has changed `Sources`: the lock then records the files, as before.
- `Csc` and `Fsc` have a new field, `SourceMasks` (after `Sources`): a script that builds the whole record by
  hand adds `SourceMasks = None`; `{ c with ... }` is unaffected.

### Fixes

- **A project for the SDK's own .NET version is imported**: `net10.0` under SDK 10, `net11.0` under SDK 11. `Import.record`
  and `Solution.lock` failed with `error NETSDK1226: Prune Package data not found` (5.1.0 and `5.2.0-preview.1` too),
  since the import hides the installed packs, where the SDK looks for that data. `AllowMissingPrunePackageData` in
  `Properties` is no longer needed; drop it, as with it the lock holds packages that .NET includes.
- **An F# project that names no version of `FSharp.Core` builds on a clean machine.** Its lock held the sha512 of the
  .NET SDK's own copy of the package (`FSharp/library-packs/`), not of the file nuget.org has under that version:
  `FSharp.Core 10.1.405: expected sha512 ..., got ...`. `Import.record`, `Solution.lock` and `Project.import` now take the
  package from the feed (`DisableImplicitLibraryPacksFolder=true`); a version in the project file is no longer needed.
  A copy an earlier import left in the package folder is refused, with the folder to delete. The feed has to have the
  package; `Properties = [ "DisableImplicitLibraryPacksFolder", "false" ]` brings the old behaviour back.
- **A package version changed in a description reaches the lock.** `Locks.generate` kept the version the lock had: with
  `FSharp.Core` changed from 8.0.100 to 8.0.200, `update-locks` left 8.0.100 without a word until `LOCK_REFRESH` named
  the package. Now only a floating version (`8.0.*`, or none) is kept, while it still fits. The next `update-locks` may
  therefore change locks that had stayed behind their descriptions.
- **A file added under a mask of `src` or `resources` reruns the compile**, with or without a lock.
  `csc` and `fsc` recorded the files they found but not the mask, so the target looked up to date.
- **The build that records a lock depends on it.** Editing or deleting the lock after that build
  did nothing until something else changed.
- **Braces and classes in the `sources` of a C# description with a lock** (`csc { project; lock }`,
  `Locks.compile`): `src/{a,b}/*.cs` was read as a folder named `{a,b}`, found nothing, and the build
  passed with an empty assembly. They are wildcards there as they are without a lock.
- **A checkout or a sibling root whose path holds `(`, `[` or `{`** (`Program Files (x86)`): a build
  from a description failed with XP003 (`fsc` always, `csc` without a lock), and so did a `Versions` or
  `VersionSuffixes` mask that starts with a root (`$(Sibling)/**`), or it matched nothing.

## 5.1.0 (2026-12-23)

fsc can come from a NuGet package, as csc could: a build no longer needs the exact .NET SDK its
locks were recorded with. The engine range is unchanged, `Xake [5.0.0, 6.0)`; existing scripts and
locks work as they are.

- **The F# compiler from a package: `fsc { toolset "<version>" }`, the script variable
  `FSC_TOOLSET`**, the twin of `csc { toolset }`. The compiler is `tools/fsharp/fsc.dll` of the
  package `Xake.FSharp.Compiler/<version>` (or `<id>/<version>`), restored into the build's package
  folder; a lock records it under `$(NuGetPackageRoot)` with its hash, and a replay restores it
  like any other package. The package is the `FSharp/` folder of an official .NET SDK, unchanged,
  published on nuget.org by `OlegZee/xake-fsharp-compiler-pack` (its
  [versions](https://www.nuget.org/packages/Xake.FSharp.Compiler)); its version is the SDK version.
  A lock no longer needs the SDK that recorded it for fsc, and `HERMETIC=on` accepts fsc without an exact
  `global.json` pin.
- **Revisions.** A fourth version part is a packaging-only revision of a compiler package.
  `toolset "10.0.403"` takes the newest revision NuGet finds (a restore of `10.0.403.*`;
  `NUGET_FETCH=off`: the newest in the package folder); `"10.0.403.1"` or `"10.0.403.0"` is exact.
  A lock records the resolved revision; `update-locks` may move it to a newer one.
  `DotNetFwk.restoreLatestRevision` and `DotNetFwk.normalizeVersion` are the primitives.
- A compiler that is ReadyToRun for another platform (a published compiler package's
  main one is linux-x64) is started with `DOTNET_ReadyToRun=0`, read from its PE header; without
  it the runtime of macOS or Linux arm64 refuses to load it (exit 134). An explicit `DOTNET_ReadyToRun` is kept.
- A compiler package's own compiler for this platform (`tools/fsharp-<rid>/`: Windows x64 and
  arm64, which load only their own images) is run in place of `tools/fsharp/fsc.dll`, after its files are
  checked against the package's `provenance.json`; the lock still names the main compiler, so it
  is the same on every OS.
- With a toolset, the default `FSharp.Core` of a .NET target is the `FSharp.Core` package (as with
  `FSHARP_CORE_VERSION`), never the compiler package's ReadyToRun copy, which fsc would copy into
  the output.
- `HERMETIC=on` message 6 (fsc from an unpinned SDK) names `FSC_TOOLSET` as the other way out.
- `FscSettingsType` has a new field, `Toolset` (after `FscVersion`); a script that builds the
  record with `FscSettings with ...` is unaffected.

## 5.0.0 (2026-11-21)

`Xake.Dotnet` 5 runs on the Xake 5 engine: the package depends on `Xake [5.0.0, 6.0)`, the
released Xake 5.0.0 (`5.0.0-preview.1` was on `[5.0.0-preview.2, 6.0)`). The major follows the
engine; the tasks, the descriptions and the hermetic part do what they did in 4.4.0, and the
locks they record are unchanged. What the engine itself changed (`File option` settings,
`File.getSysFileName` in place of `FullName`, database 0.7, the content cut-off, the critical-path
schedule) is in [Xake's 5.0.0 notes](https://github.com/OlegZee/Xake/blob/master/docs/release-notes.md).
This repository's own build scripts (`build.fsx`, `build.fsc.fsx`, the samples) run on Xake 5.0.0.

### Migrating a script

| A script that ... | changes |
|---|---|
| references `Xake.Dotnet` | `#r "nuget: Xake.Dotnet, 5.0.0"`; it brings Xake 5. Xake 5's own breaking changes apply to the script ([Xake's release notes](https://github.com/OlegZee/Xake/blob/master/docs/release-notes.md), 5.0.0): `File.Name` is the absolute path, rules and `File` compare paths ordinally on every OS, filesets ignore case unless `casesensitive`, `FileDep` / `TargetDep` carry no stamp, one `FileRule (outputs, header, recipe)` case, database 0.7 |
| uses `csc { out .. }`, `fsc { out ..; doc .. }` | nothing: the operations still take a `File` |
| writes the settings record: `{ CscSettings with Out = File.make "a.dll" }` | `Out = Some (File.make "a.dll")`; the same for `Out` and `Doc` of `FscSettings` |
| compares with `File.undefined` | `None`: no `Out` is the rule's target, as before |
| reads `settings.Out` / `settings.Doc` | they are `File option` |
| takes rule groups with `getRuleMatch "n"` (obsolete in Xake 5), as the examples in these docs did | `let! m = matched`, then `m["n"]`; the docs' examples now do so |

- **`CscSettingsType.Out`, `FscSettingsType.Out`, `FscSettingsType.Doc`: `File option`** (were `File`, with
  `File.undefined` for "not given"; Xake 5 removes `File.undefined`).
- **Paths handed to the tools** (`csc`, `fsc`, `resgen`, `msbuild`, the hermetic compilers) are
  `File.getSysFileName` (`\` on Windows), as `FullName` gave before: command lines do not change.
  The deprecated `FullName`, `File.getFullName` and `getTargetFullName` are no longer used by
  `Xake.Dotnet`; a script that uses them gets Xake 5's FS0044 warning for its own code.
- **Filesets ignore case on Linux too** (Xake 5): a `src` mask of a `csc`/`fsc` block, or of a
  description, now also takes files whose names differ from the mask only in case. Windows and
  macOS do not change.
- **The log names targets relative to the project root** (Xake 5): `Started out/Release/a.dll`,
  not the absolute path. A script or CI step that parses the log for the absolute path changes.
- **Database 0.7.** A project's `.xake` built by Xake 5 cannot be read by Xake 4 (which recreates
  it, rebuilding everything); a 4.x database is upgraded on the first Xake 5 run.

## 4.4.0 (2026-11-19)

### Source order independent of the importing OS

The same project imported on Windows and on macOS recorded its glob-expanded sources (and the
values of `/resource:` and `/additionalfile:`) in another order, and Windows recorded many more
`Recorded.Placed` entries: msbuild sorts a glob's files on the OS's spelling of the path, and `\`
sorts after the letters where `/` sorts before them. The import now records the `/` order on every
OS, so the two locks are equal. Locks recorded on macOS or Linux do not change; a Windows-recorded
lock changes once on its next import. On Windows a build from the lock can differ from that
machine's `dotnet build` for such a project (the plain SDK build differs per OS there).
[hermetic/lock.md](hermetic/lock.md).

### Legacy (non-SDK) projects: an import overlay, and a clear failure without it

A legacy csproj (`ToolsVersion`, `TargetFrameworkVersion`, no `Sdk`) is not supported natively.
[legacy-projects.md](legacy-projects.md) gives an import overlay (a targets file passed as
`CustomAfterMicrosoftCommonTargets`) that makes one importable on .NET's MSBuild: its framework,
`PackageReference` resolution, XAML `Page` items and .NET Framework reference assemblies, on every
OS. Without it the import now fails that project with `legacy (non-SDK) project; import needs
TargetFramework and PackageReference resolution — see docs/legacy-projects.md (missing: ...)`
instead of `msbuild reports no TargetFramework(s)` or a later msbuild error. SDK projects are not
affected.

### .NET Framework reference assemblies from the package on every OS

The import of a `net4*` project on Windows with a targeting pack installed recorded nothing (the
reference assemblies under `Program Files` are host paths). It now takes them from
`Microsoft.NETFramework.ReferenceAssemblies` on every OS, so a lock recorded on Windows equals the
one recorded on macOS. The project is not changed and no `PackageReference` is added (no NU1008
under central package management). [hermetic/lock.md](hermetic/lock.md).

- **`Import.RecordOptions.NetFxReferenceAssemblies`** (new): `NetFxReferenceAssemblies.Package`
  (the default) or `NetFxReferenceAssemblies.Installed` (the behaviour before).
- **`Import.RecordOptions.NetFxReferenceAssembliesVersion`** (new, default `1.0.3`): the package's
  version. A changed version changes the `net4*` locks on their next import.
- A script that writes the whole `RecordOptions` record (not `Default with`) must add both.
- Locks of other frameworks are unchanged.

### A project's version in `deps.json` from the lock

An application's `deps.json` names its own project and each referenced project with a version
(`$(Version:<file>)` in a lock recorded with `RecordOptions.VersionToken`). The build now takes it
from that project's lock -- `VersionPrefix` and the run's suffix (or a `Versions` mask), as the
project's own compile resolves `$(Version)` -- instead of reading `InformationalVersion` from the
built file. A project with `GenerateAssemblyInfo=false` and no hand-written attribute builds
with no workaround. [hermetic/lock.md](hermetic/lock.md), [hermetic/versioning.md](hermetic/versioning.md).

- **`Locks.Settings.LockOf`** (new): a project's lock by name and configuration, by default
  `locks/<name>/<cfg>.json` as `Import.RecordOptions.LockOf`. A script with another layout sets
  it; one that writes the whole `Settings` record (not `Default with`) must add it.
- A lock that is missing or records no `VersionPrefix` falls back to the file's
  `InformationalVersion` (without `+<sha>`), as in 4.3.0; with neither, the build fails naming the
  application, the file, the lock and why.
- For a project with the generated attribute the `deps.json` is the same as with 4.3.0. It
  changes where 4.3.0 read a hand-written `InformationalVersion` that is not `$(Version)`: the
  SDK writes `$(Version)`, and so does the build now.

### Declared inputs of generated binaries

A file msbuild generates that is not text (resources a menu compiler made, a `.licenses`) is kept
beside the lock and used as it is; editing what it was made from did not make the lock stale.
[hermetic/workflows.md](hermetic/workflows.md#generated-resources-and-their-inputs).

- **`XakeImport=true`**: a global property of every msbuild run of `Import.record`, for a
  project's own msbuild files to detect the import.
- **`XakeImportInput`** items: recorded in `Evaluation.Imports` (no format change); an edit fails
  the build and `Locks.check` with "run the import again". Package and SDK files are left out; a
  missing declared file fails the import.
- **Binary inputs by bytes**: a binary file in `Evaluation.Imports` (a declared PNG, a WPF
  `Resource` image) is hashed by its bytes (`FileHash.inputSha256`), text keeps the line-end
  neutral hash. Older locks still check current; the next import of a WPF project with images
  rewrites those hashes once.

### Fixes

- **Windows paths in a recorded analyzer config**: on Windows the generated `.editorconfig`
  holds `build_property.ProjectDir = C:\repo\src\App\`; the lock kept it untokenized (it
  differed from a lock recorded on macOS or Linux and named the importing machine), and the check
  for strings of this machine missed it in the lock's JSON (`C:\\repo\\...`). Such a value under
  a root is now written with `/` and tokenized (`$(ProjectRoot)/src/App/`), and the check reads
  the JSON strings unescaped. Locks recorded on macOS or Linux do not change.
- **SDK 11 parent, another SDK in the child**: a child `dotnet restore`/`dotnet msbuild`
  (package downloads, the import's restore and msbuild runs, the `msbuild` task on the .NET SDK)
  inherited the `dotnet` CLI's `MSBuildSDKsPath`, `MSBuildExtensionsPath` and `MSBUILD_EXE_PATH`
  of the parent (a build under `dotnet test` on SDK 11) and loaded that SDK's targets with the
  MSBuild of the SDK its own `global.json` picks (MSB4216, MSB4027). When the parent has them,
  they now point at the child's SDK (`DotNetFwk.childMsbuildEnvironment`).
- **Quoted one-path switch values**: SDK 11's `Csc`/`Fsc` tasks write `/sourcelink:"<path>"`;
  the command-line parser (`CscArgs`, `FscArgs`) took the quotes as part of the path, and the
  import failed with "Neither rule nor file is found for '<dir>/"<path>"'". The quotes are dropped.

## 4.3.0 (2026-11-08)

### Satellite assemblies (S71 reopened)

A C# project's culture-specific resources (`Strings.ja.resx`) are no longer dropped by the
import: the lock records them, and a script builds satellite assemblies on request, from the lock
or without one. [hermetic/lock.md](hermetic/lock.md#satellite-assemblies), [tasks.md](tasks.md#satellite).

- **`satellite { }`** (`Xake.Dotnet`): a satellite from a built main assembly (`template`) and
  resource sets, no project or lock: the version, attributes, public key and framework read from
  the template's metadata, the culture and output from the rule's target.
- **Record**: `Recorded.Satellites` with the resources per culture, written only for a project
  with culture resources (every other lock is unchanged). An F# project's are reported and left
  out; under invariant globalization a culture-shaped resource fails the import. A re-import adds
  the key to the locks of such projects.
- **Build**: `Locks.satellite settings lockPath fwk inputs`, the rule of
  `<dir>/<culture>/<Name>.resources.dll`, and `Locks.satellitesOf` to list the lock's; the
  assembly's rule builds none. `SatelliteInputs` adds translations kept outside the project
  (`resourceset`, read with `getFiles`), attributes, and whether a resource without its neutral
  one warns or fails.
- One recipe for every SDK, SDK 10's: no SDK targets read, no installed SDK needed. Byte-identical
  to `dotnet build` (SDK 8 and 10) on Linux and macOS; on Windows too, but the FileVersion of
  hand-written attributes without one. The satellites load on .NET Framework 4.8 and .NET.
- `.restext` resources are compiled (by `csc { }` too), as msbuild's `GenerateResource` does.
- Checks: the culture's spelling, the public key token against the main assembly's, the neutral
  resource names.
- Not yet: a referenced project's satellites in a run folder and their `deps.json` lines; an F#
  project's satellites from its lock.

## 4.2.0 (2026-11-07)

### The version as a token in a recorded lock

A CI build stamps its own version (`3.1.0-ci.512`) into the assemblies, an application's
`deps.json` and the packages without an import: the lock stays the same for every build. How-to:
[hermetic/versioning.md](hermetic/versioning.md).

- **Record** with `Import.RecordOptions.VersionToken = true`: msbuild runs with an
  internal marker suffix, and the import writes `$(Version)` where the project's version went
  (`InformationalVersion`, the `Version` property), the prefix as `Properties.VersionPrefix`, and
  `$(Version:<file>)` for each project's version in a recorded `deps.json`. `AssemblyVersion` and
  `FileVersion` stay literals (`<prefix>.0`), so BAML, `Recorded.Markup` and binding redirects
  do not change. Imports with any suffix write the same lock; the first one changes each entry
  once. Without the option nothing changes. A project that sets `<Version>` itself stays a
  literal (an Info line says so).
- **Build** with `Locks.Settings.VersionSuffixes` (a project mask to a suffix recipe, the first
  matching wins, masks may start with a root): the version is the prefix and `-<suffix>`, or the
  prefix alone for an empty suffix. `Versions` still gives a whole version and wins. A tokenized
  lock with no matching mask fails the build, and so does a suffix that is not a SemVer 2.0
  pre-release label (`+`, `_`, a leading `-`). A new suffix recompiles the entries with the token
  and what references them; the same suffix compiles nothing.
- **Packages**: `Locks.versionOf settings lockPath fwk` is the entry's version as the build
  stamps it, for `Pack.tokensOf`. `Pack` sets no versions of dependencies between packages: the
  nuspec's tokens do, from the dependency's `Locks.versionOf`.
- The SBOM's root component takes a tokenized version from the built assembly.
- **API**: `Locks.Settings` and `Import.RecordOptions` have a new field each: a script that
  builds them as a full record literal adds it; `{ Locks.Settings.Default with ... }` and
  `{ Import.RecordOptions.Default with ... }` need nothing.

## 4.1.0 (2026-11-06)

- **WPF projects are recorded** (S69; `Import.record` refused them). A project compiling XAML
  (`UseWPF` with `Page`/`ApplicationDefinition` items) gets runs of its own in which the markup
  compiler runs against the referenced projects' outputs, built from their locks (`OutOf`) and
  placed in the run's `OutDir`, and with the compiler running (the second markup pass compiles a
  temporary assembly). Its generated sources go into the lock, its `g.resources` beside it, its
  XAML and `Resource` files into `Evaluation.Imports`. Record the WPF projects after building
  their references ([workflows](hermetic/workflows.md#wpf-projects)).
- **The recorded BAML's references are checked** (`Recorded.Markup`, a new optional key): the
  referenced projects' assemblies the BAML names, with the version the markup compiler loaded.
  A build whose referenced output has another identity fails with "run the import again"
  instead of producing XAML that fails to load at run time. Locks without XAML do not change.
- **A project reference may name a project an earlier import recorded** (its lock exists), not
  only one of the same `Import.record` call.
- `Compilation.Resources` holds the `.resources` compiled from a `.resx` only; another
  `EmbeddedResource` with an `OutputResource` (the WPF `g.resources`) is copied beside the lock.
- The import's restore folder (`xake-record/<key>/`) is appended once: a project that starts
  from it (WPF's temporary assembly project) found no assets file.

## 4.0.0 (2026-11-03)

The first release from this repository, on `Xake` 4.0.0. The engine's own changes (patterns,
variables, typed targets) are in
[Xake's 4.0.0 notes](https://github.com/OlegZee/Xake/blob/master/docs/release-notes.md); below
is what a script that uses the .NET tasks or the hermetic library has to know.

### What the package is

- **`Xake.Dotnet` is a package of its own**, built in this repository on the published `Xake`
  package and depending on `Xake [4.0.0, 5.0)`. It carries two assemblies in
  `lib/net462` and `lib/netstandard2.0`:
  - `Xake.Dotnet` (`open Xake.Dotnet`): `csc`, `fsc`, `msbuild`, `resgen`, `resourceset`,
    project descriptions (`xake.project.json`), toolchain discovery;
  - `Xake.Hermetic.Dotnet` (`open Xake.Hermetic.Dotnet`): lock files, restore, SBOM,
    verification, deterministic packing, signing.
- The `Xake` package carries the engine only (from `4.0.0-preview.2`).
- **The hermetic part is marked "API may change"**: until that mark is removed, an incompatible
  change in it is a minor version of `Xake.Dotnet`, with a line here.

### Migration

| You had | Change in the script |
|---|---|
| `Xake` 3.x and `open Xake.Dotnet` | add `#r "nuget: Xake.Dotnet, 4.0.0"` (it brings `Xake`); `open Xake.Dotnet` unchanged |
| `Xake.Hermetic.Dotnet` 0.10.0 | replace `#r "nuget: Xake.Hermetic.Dotnet, 0.10.0"` with `#r "nuget: Xake.Dotnet, 4.0.0"`; `open Xake.Hermetic.Dotnet` unchanged |

```fsharp
// 3.x                                          // 4.0
#r "nuget: Xake, 3.15.0"                        #r "nuget: Xake.Dotnet, 4.0.0"
#r "nuget: Xake.Hermetic.Dotnet, 0.10.0"        open Xake
open Xake                                       open Xake.Dotnet
open Xake.Dotnet                                open Xake.Hermetic.Dotnet
open Xake.Hermetic.Dotnet
```

- **`Xake.Hermetic.Dotnet` ends at 0.10.0**: that package keeps working on Xake 3.x and gets no
  updates; it cannot be mixed with `Xake.Dotnet` 4.x in one script.
- The engine's migration checklist (patterns, variables, removed APIs) applies as well:
  [Xake 4.0.0, Migration checklist](https://github.com/OlegZee/Xake/blob/master/docs/release-notes.md#migration-checklist).

### Breaking: libraries read only the variable set

- **Both assemblies read their build variables only from the variable set**, never from the
  environment. `NUGET_PACKAGES`, `XAKE_CSC_SERVER`, `XAKE_CSC_JOBS`, `XAKE_FSC_JOBS` (Xake.Dotnet)
  and `CI`, `LOCK_REFRESH`, `SOURCE_DATE_EPOCH` (Xake.Hermetic.Dotnet) set only in the environment
  are ignored. A CI that relied on one declares it, e.g.
  `var "NUGET_PACKAGES" [Env "NUGET_PACKAGES"]`, `var "CSC_JOBS" [Env "XAKE_CSC_JOBS"]`,
  `var "CI" [Env "CI"]`, or passes `-d NAME=value`.
- **The package folder defaults to `<project root>/.packages`** (was `NUGET_PACKAGES`, else
  `~/.nuget/packages`). `PackageRootSource.EnvironmentVariable`/`UserProfile` are
  `[<Obsolete>]`; `HERMETIC=on` accepts the build's own folder without a variable. A child
  `dotnet restore` (and the msbuild of `Import.record`/`Project.import`) gets the folder as
  `NUGET_PACKAGES`.
- **Strict switches.** `NUGET_FETCH`, `XAKE_CSC_SERVER` (`on`/`off`, `true`/`false`, `yes`/`no`,
  `1`/`0`) and `CSC_SERVER` (`on`, `off`, keepalive seconds) fail the reading target on any other
  value; an empty value is the default. `CI` and `LOCK_STALE` keep their strict values; an empty
  `CI` is off, an empty `LOCK_STALE` is `fail`.
- `RunOptions.Default.Server` is `Shared None`; `CompilerServer.fromEnvironment` is
  `[<Obsolete>]` and returns `Shared None`. A recipe resolves the server from `CSC_SERVER`, then
  `XAKE_CSC_SERVER` (`CompilerServer.resolve`).
- `Pack.Options.Default` and `Sbom.PackageScopeOptions.Default` are the 1980 epoch always;
  `Pack.Options.current ()` and `Sbom.PackageScopeOptions.current ()` take `SOURCE_DATE_EPOCH`.
- **Optional schemas** list the variables in `--help` and the banner: `DotNetVars.Default`
  (`NUGET_PACKAGES`, `NUGET_FETCH`, `HERMETIC`, `CSC_SERVER`, `XAKE_CSC_SERVER`, `CSC_JOBS`,
  `FSC_JOBS`) and `HermeticVars.Default` (`CI`, `LOCK_REFRESH`, `LOCK_STALE`,
  `SOURCE_DATE_EPOCH`), e.g.
  `varschema { HermeticVars.Default with CI = Var.string(envVar = "CI") |> withDefault "off" }`.
  Without `envVar` a field reads `XAKE__<NAME>` (Xake 4.0).

### Breaking: Xake 4.0 patterns in masks and locks

Every mask the tasks take (`src`, `resourceset`, the masks of a description or a lock) follows
the Xake 4.0 pattern grammar: `( ) [ ] { } |` are reserved, `{a,b}` is an alternation, `[abc]` a
character class, `\` escapes, `dir/**` is every file below `dir`. See
[Xake 4.0.0, Patterns](https://github.com/OlegZee/Xake/blob/master/docs/release-notes.md#patterns).

- **The import escapes reserved characters.** The msbuild import (`Import.descriptions`,
  `Project.import`) escapes `( ) [ ] { } |` in the masks and project paths it
  records (`Foo (x86)` is written `Foo \(x86\)`), so such folders keep importing; msbuild's `*`,
  `?`, `**` stay wildcards and `dir/**` is still written `dir/**/*`. Descriptions and locks
  change only for paths holding those characters; one written by Xake 3.x or
  `Xake.Hermetic.Dotnet` 0.10 with such a path needs a re-import (`import`, then
  `update-locks`).
- A hand-written mask (`src !!"..."`, a description's `sources`) that holds a literal `(`, `)`
  or `|` is an `XPnnn` error, and `[...]`, `{a,b}` change meaning; escape them with `\`, or use
  `PatternAst.escapePath` for a real path.
