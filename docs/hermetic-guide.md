# Locked builds: the guide

A **lock** is a JSON file in git that says exactly what the C# or F# compiler is handed: the options, the
sources, and every reference, analyzer and the compiler itself with a SHA-256. The build compiles from
the lock, on any machine, without msbuild. When something it names is missing, it is restored; when
something differs, the build fails and says what.

A lock never updates itself. You update it on purpose, and the change shows in the pull request.

## Which way is yours

A project is described in one place. The lock is made from it.

| You have | You describe the project in | You make or update the lock with | Section |
|---|---|---|---|
| sources and no project file | the build script, `csc { ... }` / `fsc { ... }` | the first build | [1](#1-a-library-from-sources) |
| `.csproj` / `.fsproj` files | the project files, as now | `update-locks` | [2](#2-a-solution) |
| many projects, and you want no msbuild | `xake.project.json` files | `update-locks` | [2](#2-a-solution) and [3](#3-the-same-without-msbuild) |

If you have project files, take the second way: msbuild is asked once, when a lock is made, and its answer is
recorded. All three can live in one script.

Everything here is in the package `Xake.Dotnet`; the scripts start with:

```fsharp
#r "nuget: Xake.Dotnet, 5.3.0"   // brings Xake

open Xake
open Xake.Dotnet
open Xake.Hermetic.Dotnet        // adds `lock` to csc and fsc, and the modules used below
```

You need the .NET SDK, 8.0 or newer. Run a script with `dotnet fsi build.fsx -- -- <target>`. The scripts
here were run as printed (macOS).

## 1. A library from sources

Add `lock` as the last operation of a block:

```fsharp
do xakeScript {
    var "HERMETIC" "on"
    var "CSC_TOOLSET" "4.12.0"
    var "FSC_TOOLSET" "10.0.403"
    var "NETCORE_REF_VERSION" "8.0.0"

    "main" <== [ "out/app.dll"; "out/lib.dll" ]

    "out/app.dll" ..> csc {
        targetfwk "net8.0"
        target Library
        src !!"src/app/**/*.cs"
        lock "locks/app.json"
    }
    "out/lib.dll" ..> fsc {
        targetfwk "net8.0"
        target Library
        src (!!"src/lib/Lib.fs")
        lock "locks/lib.json"
    }
}
```

The first `dotnet fsi build.fsx` writes both locks and compiles. **Commit** `build.fsx` and `locks/`; ignore
`out/`, `obj/`, `.packages/` and `.xake*`.

The four variables make the locks work on another machine:

- `CSC_TOOLSET`, `FSC_TOOLSET`: the compilers come from NuGet packages, not from the SDK that happens to be
  installed ([C#](tasks.md#csc), [F#](tasks.md#fsc)). This version of fsc needs the .NET 10 runtime.
- `NETCORE_REF_VERSION`: so do the `net8.0` reference assemblies. .NET Framework and netstandard references
  are always packages.
- `HERMETIC=on` checks it: a lock that names a file no other machine can get is refused, with the name of
  the variable to set. Without it such a lock is written; for a compiler of the SDK the console warns:
  `warning: 'lib': depends on the .NET SDK 10.0.401 but global.json does not pin it exactly; ...`.

### What happens on a change

| You | The next build |
|---|---|
| add, rename or delete a file under a mask of `src` | compiles it; the lock keeps the mask and does not change |
| change a setting: a reference, a version, an option, the mask | fails and lists the differences, once the target reruns |
| add a file to a list (`src/lib/Lib.fs` above) | the same: a list is recorded file by file |

(In 5.1.0 a lock holds files, not masks, so an added file is a difference too.)

```
[ERROR] 2> 'app': the resolved compilation differs from the lock 'locks/app.json':
- Reference $(NuGetPackageRoot)/microsoft.netcore.app.ref/8.0.0/ref/net8.0/Microsoft.CSharp.dll
...
Update the lock deliberately: delete 'locks/app.json', or run the target that calls Lock.record "locks/app.json".
```

**To update a lock**, delete it and build, then review its diff.

An edit of the script alone does not rerun an up-to-date target, so a changed setting may show only when a
source changes, or on CI, where everything is built. To check at any time, resolve the block and compare:
[`Lock.verify`](hermetic/workflows.md#the-script).

## 2. A solution

Projects that reference each other, and one answer to where each of them has its files. Since 5.3.0 in this form; the guides of
[5.2.0](https://github.com/OlegZee/Xake.Dotnet/blob/v5.2.0/docs/hermetic-guide.md#2-a-solution) and of
[older versions](https://github.com/OlegZee/Xake.Dotnet/blob/466b0a1/docs/hermetic-guide.md#2-a-solution-of-project-files).

```fsharp
let solution = {
    Solution.Default with
        Projects = [ "src/*/*.csproj"; "src/*/*.fsproj" ]
        Lock     = "locks/$(project)/$(configuration).json"
        Output   = "out/$(configuration)/$(framework)/$(project)"
        Publish  = "publish/$(configuration)/$(framework)/$(project)" }

do xakeScript {
    "main" <== [ "build" ]

    command "update-locks" { do! Solution.lock solution "Release" }
    command "check-locks"  { do! Solution.check solution "Release" }
    command "build"        { do! Solution.build solution "Release" }
    command "publish"      { do! Solution.publish solution "Release" }

    rules (Solution.rules [ solution ])
}
```

`solution` says which projects there are and where files go; every call takes it and a configuration.

| Field | The place of |
|---|---|
| `Lock` | a project's lock; it holds all frameworks of the project |
| `Output` | the folder of an assembly, with its docs and satellites |
| `Publish` | the folder to start an application or a test project from, with the files of its packages |

All assemblies in one folder? Leave `$(project)` out of `Output`. A configuration besides Debug and Release is named in `Configurations`.

```bash
dotnet fsi build.fsx -- -- update-locks   # asks msbuild, writes the locks
dotnet fsi build.fsx -- -- build          # compiles from the locks, no msbuild
dotnet fsi build.fsx -- -- publish        # publish/Release/net8.0/App/App.dll and all it needs
```

**Commit** the project files and `locks/`, with the `*.files` folders in it. The build reads the locks and the list of
projects, nothing else. Referenced projects are built first, C# to F# too.

The paths are yours: change the text and both the rules and the files follow. The ones above are the defaults, so
`{ Solution.Default with Projects = ... }` is enough. To change a rule, or to build several brands from one set of projects:
[the reference](hermetic/lock.md#a-solution-solution).

### Before the first `update-locks`

**Pin the SDK.** msbuild takes the compiler and analyzers from the SDK, so the locks of project files need that very
version on another machine:

```json
{ "sdk": { "version": "10.0.405", "rollForward": "disable" } }
```

Without the pin `update-locks` warns, and a machine without that SDK is told to install it. To need no
particular SDK, reference the compilers as packages ([how](hermetic/lock.md#prerequisites)).

### What happens on a change

| You | The next build |
|---|---|
| add, rename or delete a `.cs` file | compiles it; the locks stay |
| change a project file, `Directory.Build.props`, a package version; add an `.fs` file | fails: `the lock '...' is stale: '.../Core.csproj' changed since the import that wrote it; ...` |
| add a project | fails: `no Release lock for 'New' ('locks/New/Release.json'); ...` |

**To update the locks**, run `update-locks` and review the diff. `check-locks` finds the same without building.
`-d LOCK_STALE=warn` builds with a stale lock and a warning, for a quick local try; under `CI=on` it is ignored.

More: [WPF, generated resources, commit ids](hermetic/workflows.md#b-developer-an-imported-msbuild-project),
[old-style project files](legacy-projects.md), [versions](hermetic/versioning.md),
[what a lock records](hermetic/lock.md#recorded-locks-importrecord).

## 3. The same without msbuild

The project file can be a `xake.project.json`, written by you. msbuild then does nothing but restore packages.
Xake.Dotnet is described this way. `src/Lib/xake.project.json`:

```json
{ "name": "Lib", "project": "Lib.fsproj", "language": "fsharp", "kind": "library",
  "frameworks": ["netstandard2.0"], "sources": ["Lib.fs"], "projectRefs": ["Core"],
  "packages": [{ "id": "FSharp.Core", "version": "8.0.100" }] }
```

`project` gives the project's folder; the file itself does not have to exist. `projectRefs` are names of other projects of
the solution, a project file among them if you like. All fields: [description.md](description.md).

The script is that of section 2 with two lines of its own:

```fsharp
Projects = [ "src/*/xake.project.json" ]     // or added to the project files
```

```fsharp
var "FSC_TOOLSET" "10.0.403"                 // in xakeScript: the compiler as a package, as in section 1
```

Everything else is the same: what to commit (and the descriptions), the commands, what makes a lock stale.

Versions: `update-locks` takes a version you name (`8.0.100`) as it is. One you leave open (`8.0.*`) stays where it was locked;
`update-locks -d LOCK_REFRESH=FSharp.Core` (or `*`) lets it move.

More: [how such a lock is made](hermetic/lock.md#xake-generated-locks).

## 4. CI and offline builds

```bash
dotnet fsi build.fsx -- -- -d CI=on
```

`CI=on` makes a missing lock an error in a `csc` / `fsc` block, where a developer's build would write one. The
other two ways fail on a missing or stale lock everywhere. The runner's own `CI` variable is not read unless the
script says so: `var "CI" [Env "CI"]`.

- Do not run `update-locks` on CI: it writes locks.
- Do not cache `.xake`: a fresh checkout is what makes every target build and every lock count.
- Cache the package folder, `.packages` (another place: `var "NUGET_PACKAGES" "<dir>"`), keyed by `locks/`.

**Offline**: the folder `.packages` left by one build with the network has everything the locks name.

```bash
dotnet fsi build.fsx -- -- -d CI=on -d NUGET_FETCH=off
```

A package that is not there fails the build, by name. `dotnet fsi` finds the packages of its own `#r` lines in the
machine's NuGet cache, so that has to be filled as well.

### Hermetic mode

`HERMETIC=on` (section 1) refuses a lock that names anything but the checkout and the package folder. It matters for
blocks and descriptions, whose compilers and references come from the SDK unless you say otherwise. A lock of section 2
records the SDK as a requirement in any case. What it asks for, and every message:
[hermetic/hermetic-mode.md](hermetic/hermetic-mode.md).

A complete runner setup for GitHub Actions and GitLab: [hermetic/workflows.md](hermetic/workflows.md#d-ci-github-actions-and-gitlab-ci).

## 5. After the build

| To | Use |
|---|---|
| list what went into an assembly or a package (CycloneDX) | [`Sbom`](hermetic/nuget-sbom.md) |
| compare a shipped file with your build | [`Verify`](hermetic/verify.md) |
| write a nupkg with the same bytes every time | [`Pack`](hermetic/pack.md) |
| sign files, or re-sign a strong name | [`Sign`](hermetic/signing.md), [`StrongName`](hermetic/strongname.md) |
| tune or switch off the compiler server | [csc-server.md](csc-server.md) |

## Troubleshooting

### The compiler is missing

On a machine that does not have the compiler the lock names, `Lock.compile` and `Lock.build`
explain why. `<name>` is the assembly name.

| Message | Cause | Fix |
|---|---|---|
| `'<name>': the lock needs the .NET SDK <v> (prerequisite from $(ProjectRoot)/global.json), which is not installed under '<root>'; install it (dotnet-install --version <v> --install-dir <root>)` | the lock's entry has the SDK as a prerequisite (an exact `global.json` pin) and this machine lacks it; checked before anything else | run the `dotnet-install` command from the message |
| `'<name>': the lock names the compiler of SDK <version> (<path>), which is not installed; install that SDK or re-import with the installed one` | the lock was made with another SDK | install that SDK, or re-import (or re-record) and commit the new lock; pin the SDK in `global.json` |
| `'<name>': the compiler <path> is not available and restoring <id> <version> did not provide it` | a compiler package (`toolset "<version>"`) could not be restored | check the feed and credentials; delete a partial package folder |
| `'<name>': the compiler <path> named by the lock is not installed` | a path under the SDK root, but not under `sdk/` | re-import on this machine |
| `'<name>': the compiler <path> named by the lock does not exist` | anywhere else | re-import or re-record |
| `'<name>': the compiler <path> does not exist` | from `Csc.run` directly (no lock involved) | check `cscpath`, `toolset`/`CSC_TOOLSET` or the SDK (`global.json`); for `Fsc.run`, `toolset`/`FSC_TOOLSET` or the SDK |

### A hash mismatch

```
('<name>') hash mismatch:
<path>: expected <sha256>, got <sha256>
<path>: expected <sha256>, got missing
```

| Pattern | Cause |
|---|---|
| `got missing` for many files under the package folder | fetching is off (`nofetch`), or the lock is read against a different package folder than the one restored into ([restore](hermetic/restore.md)) |
| a single package file with a different hash | the package in the cache is not the one recorded; clear that package directory and build again |
| the compiler | a different SDK or toolset build under the same path |
| a file your own script builds | a locally built reference was recorded with its hash; keep such references out of a `csc { lock }` block, or describe the projects (section 2 or 3) |

### No target framework

```
'<name>': csc needs a target framework: set targetfwk in the csc block or the NETFX-TARGET script variable (e.g. targetfwk "netstandard2.0"); the SDK's own framework could not be determined
```

Add `targetfwk` to the block, or set `NETFX-TARGET` for the whole script
(`-d NETFX-TARGET:net-4.6.2`). `fsc` reports the same.

### Other messages

| Message | Cause |
|---|---|
| `FSharp.Core <v>: expected sha512 <a>, got <b>` | a lock written by `Xake.Dotnet` 5.1 or older, with the SDK's own copy of the package: update the locks. With a new lock, that copy is in this machine's package folder (`NUGET_PACKAGES` set to a shared one): delete `fsharp.core/<v>` there |
| `FSharp.Core <v> in the package folder is the .NET SDK's own copy ...; delete '<dir>' and import again` | an earlier restore left that copy there, and NuGet does not fetch what it has; delete the folder the message names and update the locks |
| `no Release lock for '<name>' ('<lock>'); update the locks ...` | a new project, or a lock that was not committed: run `update-locks` |
| `project '<name>' is not in the lock (<entries>)` | wrong name, or a `csc { lock }` path shared by two blocks |
| `project '<name>' is in the lock for N frameworks (...); ask for one with Lock.entryFor` | use `Lock.entryFor framework name` |
| `('<name>') restoring the packages the lock names failed:` followed by `<id> <version>: not restored (expected it at '<dir>')` | the restore could not download; the restore's own output is in the log at verbose level |
| `'<name>': the lock needs $(SourceRevisionId) but no git repository was found at or above '<dir>' ...` | the lock was imported from a git checkout with SourceLink; compile it inside a checkout, not an exported copy |
| `lock written by an older Xake (flat format with 'Projects'/'Args'); re-import` | a lock from an unreleased pre-0.1 format |
| `ImportOptions.Projects is empty: ...` | the script ran from the wrong directory and filtered its project list to nothing |
| `'<token>' is not a valid root token: expected the form $(Name)` | an extra root in `ImportOptions.Roots` or `Roots.make` |
| `sign { target "<mask>" }: no ...signer... given` | add the `signer` operation |

### The output is not byte-identical to `dotnet build`

- The SDK differs: compare `Dependencies.Compiler.Version` in the lock with the SDK msbuild used.
- The checkout path differs: csc embeds absolute paths. Build in the same directory, or add a
  `/pathmap`.
- The baseline reused stale output: build it with `-t:Rebuild` and the same
  `IntermediateOutputPath` (`obj/xake/<framework>/<variant>/`).
- A composed `csc {}` block does not pass `/deterministic` unless you add it with `args`.

## More

[All pages](hermetic/README.md), the lock in full: [hermetic/lock.md](hermetic/lock.md). Why it is built this way, and its
limits: [hermetic-architecture.md](hermetic-architecture.md). From the older import, `Project.import`:
[hermetic/project-import.md](hermetic/project-import.md).
