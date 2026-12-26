# Workflows: from a developer's lock to a CI build

This page walks through the everyday flows of a team that uses `Xake.Hermetic.Dotnet`: a
developer records a lock and commits it, a teammate builds from it, CI builds from it and must
fail when the lock is missing or stale, and a release build turns the result into SBOMs and
packages. Each scenario says what happens, what to write in `build.fsx`, what to commit, what
the machine needs, and what the failure messages look like.

Versions: the snippets reference `Xake.Dotnet 5.2.0`, which carries `Xake.Hermetic.Dotnet` and
brings `Xake`. The **(run)** marks below were made on the earlier separate packages
`Xake 3.4.0.21` and `Xake.Hermetic.Dotnet 0.1.0.22`.

Marks used below:

- **(run)**: the snippet or message was run for this page (macOS, SDK 8.0.425 pinned by
  `global.json`, the published packages above, scratch folders under `/tmp`).
- **(untested)**: written from the source, not run.

Reference pages: [lock.md](lock.md), [restore.md](restore.md), [nuget-sbom.md](nuget-sbom.md),
[verify.md](verify.md), [pack.md](pack.md), [signing.md](signing.md), the task-oriented
[guide](../hermetic-guide.md), the compiler server note [../csc-server.md](../csc-server.md).

## What goes into the repository

| File | Commit? | Why |
|---|---|---|
| `build.fsx` | yes | the build itself |
| `locks/*.json` | **yes** | the lock is the reviewed record of what the compiler reads |
| sources, `.csproj`, `Directory.Build.props` | yes | inputs |
| `global.json` | yes | selects the SDK for `dotnet fsi`, for msbuild and for the SDK compiler |
| `nuget.config` | yes, when you use your own feeds | the restore reads it (see C) |
| `.xake` (the build database) | **no** | per machine; it is in `.gitignore` as `.xake*` |
| `obj/`, `out/`, `.packages/` | no | build products and package folders |

A lock never contains a machine path. Paths are written against three tokens,
`$(ProjectRoot)`, `$(NuGetPackageRoot)` and `$(DotnetRoot)`, and expanded on read
([lock.md](lock.md)). The same lock therefore works in any checkout directory, with any NuGet
cache location.

## A. Developer: a composed `csc {}` block

### What happens

`Lock.build path c` (and its sugar `csc { ...; lock path }` / `fsc { ...; lock path }`; `c` is a
`Lock.Compilation`, C# or F#) has three cases
(`Lock.buildWith` in `src/hermetic/Lock.fs`):

| State of the lock file | What the build does |
|---|---|
| missing | records the resolved compilation, hashed, and compiles it |
| present, the resolved settings match | compiles the **recorded** entry; the runner checks every recorded SHA-256 |
| present, the settings differ | fails with the differences; nothing is written |

"Match" is structural: sources (the masks of `src`, when it has any, not the files), options, defines, reference and analyzer paths, compiler path
and version. Hashes are compared by the runner, against the files on disk, when the recorded
entry is compiled.

### The script

One recipe holds the settings, so the build, the update and the check use the same ones
**(run)**:

```fsharp
#r "nuget: Xake.Dotnet, 5.2.0"   // brings Xake
open Xake
open Xake.Dotnet
open Xake.Hermetic.Dotnet

let app = recipe {
    let! c = csc {
        targetfwk "net-4.6.2"
        target Library
        src !!"src/*.cs"
        grefs ["System.dll"]
        args ["/deterministic"]
        out (File.make "out/app.dll")
        resolve }
    return Lock.Compilation.Csc c }

do xakeScript {
    var "CSC_TOOLSET" "4.12.0"          // the compiler is a NuGet package, see below
    rules [
        "build" <== [ "out/app.dll" ]

        "out/app.dll" ..> recipe {
            let! c = app
            do! Lock.build "locks/app.json" c
        }

        "update-locks" => recipe {
            let! c = app
            do! Lock.record "locks/app.json" c
        }

        "check-locks" => recipe {
            let! c = app
            let! diff = Lock.verify "locks/app.json" c
            if not (List.isEmpty diff) then
                failwithf "locks/app.json is stale:\n%s" (String.concat "\n" diff)
        }
    ]
}
```

### Step by step

1. `dotnet fsi build.fsx -- -- build`. There is no lock: it is recorded at `locks/app.json`
   and the assembly is compiled **(run)**.
2. Run it again with nothing changed. The target is skipped as up to date; the lock is not
   rewritten, not even its timestamp **(run)**.
3. Add `src/Extra.cs`. The target rebuilds with it, and the lock does not change: it holds the mask
   `$(ProjectRoot)/src/*.cs`. Change a setting instead, for example `grefs`, and the build fails:

   ```
   [ERROR] 2> 'app': the resolved compilation differs from the lock 'locks/app.json':
   + Reference $(NuGetPackageRoot)/microsoft.netframework.referenceassemblies.net462/1.0.3/build/.NETFramework/v4.6.2/System.Xml.dll
   Update the lock deliberately: delete 'locks/app.json', or run the target that calls Lock.record "locks/app.json".
   ```

   Exit code 2. `check-locks` catches it without building.
4. Accept the change on purpose: `dotnet fsi build.fsx -- -- update-locks`, then `build`
   passes **(run)**. Review the lock diff in the same PR as the source change.
5. `dotnet fsi build.fsx -- -- check-locks` compiles nothing and writes nothing. It fails with
   `locks/app.json is stale:` and the same diff lines, exit code 2 **(run)**.

### The compiler: `toolset` / `CSC_TOOLSET`

Without a toolset the lock names the SDK's compiler **(run)**:

```
"Compiler": { "Tool": "csc", "Path": "$(DotnetRoot)/sdk/8.0.425/Roslyn/bincore/csc.dll", ... "Version": "4.11.0-3.25569.22" }
```

Every machine then needs exactly that SDK, or the build fails with a compiler drift (see D).
With `toolset "4.12.0"` in the block, or the script variable `CSC_TOOLSET` for every block that
names none, the compiler is `Microsoft.Net.Compilers.Toolset` from the package folder, and a
machine that does not have it restores it **(run)**:

```
"Compiler": { "Tool": "csc", "Path": "$(NuGetPackageRoot)/microsoft.net.compilers.toolset/4.12.0/tasks/netcore/bincore/csc.dll", ... }
```

Precedence: `cscpath`, then the block's `toolset`, then `CSC_TOOLSET`, then the SDK
([../tasks.md](../tasks.md#compiler-toolset-for-the-whole-script)). Set it in the script
(`var "CSC_TOOLSET" "4.12.0"`) rather than on the command line, so every machine gets the
same value.

F# has the same since 5.1: `toolset "10.0.403"` in an `fsc {}` block, else `FSC_TOOLSET`, takes fsc
from the package `Xake.FSharp.Compiler`, whose version is the SDK version
([../tasks.md](../tasks.md#fsc)).

### The SDK: `global.json`

Commit a `global.json` with an exact pin:

```json
{ "sdk": { "version": "8.0.425", "rollForward": "disable" } }
```

It selects the SDK for `dotnet fsi` itself, for the SDK compiler (`DotNetFwk` asks
`dotnet --version` in the project root) and for msbuild in scenario B. A pin the machine does
not have makes `dotnet fsi` fail before Xake starts: "A compatible .NET SDK was not found.
Requested SDK version: ..." **(run)**. With `CSC_TOOLSET` and `FSC_TOOLSET` the composed compiles no
longer depend on the SDK's compilers, but `dotnet fsi` still does.

A lock entry that names the SDK's compiler (a composed `csc {}` or `fsc {}` without a toolset, an
imported project without a compiler package) records the exactly pinned SDK as a **prerequisite**
(`"Prerequisites": [ { "Kind": "dotnet-sdk", "Version": "8.0.425", "Pin":
"$(ProjectRoot)/global.json" } ]` under `Dependencies`), and a build from the lock checks it
first ([lock.md](lock.md#prerequisites)). Without the exact pin the recording warns `'<name>':
depends on the .NET SDK <v> but global.json does not pin it exactly; the lock will only build
where that SDK is installed`.

## B. Developer: an imported msbuild project

The script, what to commit and when to update the locks: [the guide, section 2](../hermetic-guide.md#2-a-solution).
What a lock of a project records: [lock.md](lock.md#recorded-locks-importrecord). A script on the older `Project.import`:
[project-import.md](project-import.md). This section has the special cases.

### WPF projects

A WPF project's markup compiler loads every assembly the project references, so the import
needs them built. Record the other projects, build them from their locks (every configuration
the import records), then record the WPF projects in a second `Import.record`; their
references to the projects of the first call are allowed because those locks exist:

```fsharp
let! _ = Import.record options others
do! need [ for cfg in options.Configurations -> $"build-{cfg}" ]   // the referenced outputs, OutOf
let! _ = Import.record options wpfProjects
```

An output that is not built fails the import naming it. The build then compiles the WPF
project from its lock like any other: the generated sources are in the lock, the
`g.resources` beside it.

### Generated resources and their inputs

A tool that runs in the build before the compiler (a menu compiler, an icon packer) writes a
binary file the compiler embeds. The import copies that file beside the lock and the build uses
it as it is, so the lock must know what it was made from, or an edited input is silently
ignored. The add-on's msbuild file declares the inputs as `XakeImportInput` items; the import
records them in `Evaluation.Imports` with their hashes (text by content with CRLF read as LF,
binary by bytes), and an edit fails the build and `Locks.check` with "run the import again":

```xml
<!-- the add-on's .targets, or the project's Directory.Build.targets -->
<ItemGroup Condition="'$(XakeImport)' == 'true'">
  <XakeImportInput Include="Menus/menu.src;Menus/ids.h;Menus/Images/*.png" />
</ItemGroup>
```

`XakeImport` is `true` in every msbuild run of `Import.record` and unset otherwise; the
condition is optional (outside an import nothing reads the item). Inputs only known when the
tool's target runs are added there, before `Compile`:

```xml
<Target Name="CompileMenus" BeforeTargets="CoreCompile" Inputs="@(MenuSource)" Outputs="$(IntermediateOutputPath)Menus.bin">
  <!-- ... the tool writes Menus.bin and adds it as an EmbeddedResource ... -->
  <ItemGroup Condition="'$(XakeImport)' == 'true'"><XakeImportInput Include="@(MenuSource);@(MenuImage)" /></ItemGroup>
</Target>
```

A declared file from a package or the SDK is left out (pinned by its version); a declared file
that does not exist fails the import. Run the import again after changing the declaration.

### `$(SourceRevisionId)`

A project with SourceLink writes the commit sha into generated files. The import replaces it
with the token `$(SourceRevisionId)`, so the lock does not change with every commit.
`Lock.compile` resolves it from the checkout's `.git` (no `git` executable, detached `HEAD`
works). Outside a repository it fails: `'<name>': the lock needs $(SourceRevisionId) but no git
repository was found at or above '<dir>' -- a lock that needs a revision must be compiled in a
repository`. A `git archive` copy is not a repository.

### Importing a project description

The other import turns a project file into its description (`xake.project.json`,
[description.md](description.md)) instead of a lock. msbuild evaluates the project under the
global properties the script passes (no targets run, nothing is restored), and the description
is rewritten only when its content changes. It is an explicit command, not a rule:

```fsharp
let projects = [ "src/core/Xake.fsproj"; "src/dotnet/Xake.Dotnet.fsproj" ]

command "import" {
    let! imported = Import.descriptions projects Description.beside [ "Configuration", "Release" ]
    for i in imported do
        do! trace Info "%s: %d msbuild files read" i.Description i.Inputs.Length
}
```

A variant msbuild evaluates differently is a separate description: import it with that
variant's properties into a folder of its own, e.g.
`Import.descriptions projects (fun p -> $"acme/{Path.GetFileNameWithoutExtension p}.json") [ "Brand", "Acme" ]`.
Each result carries `Inputs`, the msbuild files the evaluation read (repository files only,
relative to the project root, sorted), and `Dropped`, what msbuild knows that the description
has no field for; the latter is also logged. **(untested as a script; the tests run it)**

The whole flow as one script is Xake's own `build.fsc.fsx` (readme "The declarative build"):
`import` records each description in `xake.fingerprints` with `i.Inputs`, `update-locks` writes
the locks, `build` compiles from the committed files: it stops at a lock whose description changed and warns of a project
file changed since the import, where `check` fails. **(run)**

## C. Teammate or fresh machine

A teammate clones, runs `dotnet fsi build.fsx -- -- build`, and gets the same compilation.
What makes that work is the restore step inside `Lock.compile` and `Lock.build`.

### What is restored

`Lock.compileWith` calls `Restore.ensure` with `Lock.restoreRequest [entry]`: every compiler,
reference and analyzer path the entry names. A path under the package folder names its own
package (`<root>/<id>/<version>/...`), so the missing files group into a list of
`(id, version)`. Paths outside the package folder (SDK packs, the SDK compiler, project outputs)
are not restorable and are left to the hash check.

| Item | Restored? |
|---|---|
| reference and analyzer packages under `$(NuGetPackageRoot)` | yes |
| a toolset compiler (`toolset`, `CSC_TOOLSET`) | yes |
| an SDK compiler under `$(DotnetRoot)/sdk/<v>` | no: `the lock names the compiler of SDK <v> (<path>), which is not installed; install that SDK or re-import with the installed one` |
| SDK reference packs and analyzers under `$(DotnetRoot)` | no: they come with the SDK; a missing one reads `got missing` in the hash check |
| packages of the graph that the compiler does not read | no (runtime-only, build-only packages) |

For a composed `csc {}` block two more restores happen earlier, when the settings are resolved
(`Csc.ofSettings`): the toolset package, and the reference assemblies of the target framework
(`Microsoft.NETFramework.ReferenceAssemblies.<moniker>` or `NETStandard.Library`).

Measured on a cold folder (`NUGET_PACKAGES=/tmp/cold-pkgs`): the imported `Hello` restored 5
packages in one restore and compiled; the composed block restored the toolset and the reference
assemblies and compiled **(run)**.

### Where it restores from

One `dotnet restore` of a synthesized project, `obj/xake/restore/<n>/restore.csproj` under the
build's project root, with one `PackageDownload` per missing package at an exact version
(`[1.2.3]`), and the package folder passed as `NUGET_PACKAGES`
(`DotNetFwk.downloadPackages`). Consequences:

- **NuGet sources are the machine's normal configuration.** NuGet looks for `nuget.config`
  from the synthesized project's directory upwards, so the repository's `nuget.config` (and the
  user-level and machine-wide configs) apply. A company feed declared in the repository works.
- **Credentials** are whatever NuGet itself uses: `packageSourceCredentials` in a config file,
  a credential provider, or the `NuGetPackageSourceCredentials_<source name>` environment
  variable **(untested)**. Xake adds nothing. A failure reads `restoring N package(s) into
  '<folder>' failed with exit code 1 (see '<project>'): <ids>`; NuGet's own message is in the
  log at verbose level (`filelog "build.log" Verbosity.Diag`).
- `Directory.Build.props`/`.targets`, `Directory.Packages.props` and central package management
  are switched off for that one restore, and `NuGetAudit=false`.
- A failed attempt's project stays on disk for a manual re-run.

Exception: the composed block's reference-assembly restore (`DotNetFwk`, before any lock is
read) runs from a folder under the system temp directory, so a repository `nuget.config` is
not seen there, only the user-level and machine configs. See Gaps.

### What is verified

Two levels, both from source (`Restore.verify`, `Csc.run`):

| Check | When | What is compared |
|---|---|---|
| package | only for packages **restored in this run** | the package directory exists, and `.nupkg.metadata`'s `contentHash` equals the lock's `Sha512` (skipped when the lock has no sha512 for it, e.g. a composed lock, whose package graph is empty) |
| file | every compile, every hashed file | SHA-256 of every reference, analyzer and the compiler against the lock |

A package already in the folder is not sha512-checked; its files are SHA-256-checked by the
runner, which is the check that gates the compile. The nupkg itself is not re-hashed: the
`contentHash` NuGet wrote is trusted ([restore.md](restore.md#left-open)).

### Memoization

- Nothing missing: one `File.Exists` per path, no process, no network.
- Restored packages are memoized per process (folder + id + version), so a hundred entries
  naming one package launch one restore.
- One restore at a time per package folder (a `Resource` of 1); the missing set is recomputed
  after waiting.

### `Restore.Options`

| Field | Default | Meaning |
|---|---|---|
| `PackageRoot` | `None` | the package folder; `None` is the build's: the build variable `NUGET_PACKAGES`, else `.packages` under the project root |
| `Enabled` | `true` | whether a missing package may be downloaded; `true` follows the build variable `NUGET_FETCH` (off when it says `off`), `false` is off regardless |

Three ways to choose the folder:

| How | Covers | Notes |
|---|---|---|
| `var "NUGET_PACKAGES" ".nuget/packages"` (or `-d NUGET_PACKAGES=<dir>`) | the build: `Lock.load`, every restore, `csc { lock }`, `fsc { lock }`, `Project.import`, the base's reference packs and toolset; the lock writes it as `$(NuGetPackageRoot)` | the recommended way; unset, the folder is `.packages` under the project root (Xake 4.0) |
| `NUGET_PACKAGES=<dir>` in the environment | `dotnet fsi`'s own `#r "nuget:"`; the build only through `var "NUGET_PACKAGES" [Env "NUGET_PACKAGES"]` | Xake 4.0 no longer reads it by itself |
| `Restore.into ".packages"` + `Lock.loadWith (Roots.packageRootOverride ...)` + `Lock.compileWith` | imported locks compiled through `compileWith` | the folder is relative to the project root; must appear in both places |

`csc { ...; lock "p"; nofetch }` forbids downloads (`Enabled = false`; it was `norestore`
before 0.2); `-d NUGET_FETCH=off` does the same for the whole build. The per-target
`packageroot "<dir>"` was removed in 0.2: the package folder is one per build. The base's
`NUGET_PACKAGES` and `NUGET_FETCH` *script variables* reach this side too (`Restore.resolve`:
`DotNetFwk.packageRoot`, `fetchEnabled`).

The `Restore.into` form, from [restore.md](restore.md) (run by the maintainers on repo-a,
not for this page):

```fsharp
let loadLock path = recipe {
    let! options = Restore.into ".packages"
    let! lock = Lock.loadWith (Roots.packageRootOverride (Restore.packageRoot options)) path
    return options, lock
}

// a target that fills the folder from the whole lock, for a CI cache step
"restore" => recipe {
    let! options, lock = loadLock "locks/hello.json"
    do! Lock.restore options lock
}

// in the compile rule
let! options, lock = loadLock "locks/hello.json"
let entry = Lock.entryFor "netstandard2.0" "Hello" lock
do! Lock.compileWith { Lock.Options.Default with Restore = options } entry
```

`Lock.compileWith` with explicit options does not resolve the compiler server: it uses
`RunOptions.Default`, whose `Server` is `Shared None`. `Lock.compile` resolves it from the build
variables `CSC_SERVER`, then `XAKE_CSC_SERVER`.

## D. CI: GitHub Actions and GitLab CI

### The recommended setup: `HERMETIC=on`

Set `HERMETIC=on` for CI (with `CI`, which the runner sets): every lock is then *complete* --
it names nothing outside the checkout and the build's package folder except an exactly pinned
.NET SDK, declared as a prerequisite -- and the runner needs only the checkout, the package
folder (cached, or fetched) and that SDK. A lock recorded without the mode that names
`$(DotnetRoot)/packs/...` or the SDK's csc fails on CI with
`... re-record it with HERMETIC=on`. The minimal configuration is in
[../hermetic-guide.md](../hermetic-guide.md#hermetic-mode) and the rules in
[hermetic-mode.md](hermetic-mode.md); developers set it too (in the script, `var "HERMETIC"
"on"`), so the locks they record pass on CI.

### What CI must do

1. Install the SDK `global.json` names.
2. Restore the package cache (optional, for speed).
3. Fail when a lock is missing or stale.
4. Build from the committed locks.
5. Fail when the build changed or created a lock.

### The missing lock

Under CI a missing lock fails the build, before anything is recorded or compiled
(`Lock.buildWith`, hence `Lock.build` and `csc { lock }`; [lock.md](lock.md#what-happens-step-by-step)):

```
'app': the lock 'locks/app.json' is not there. Under CI a lock is never recorded: record it
on a developer machine (build once, or run the target that calls Lock.record
"locks/app.json", e.g. update-locks) and commit it.
```

"Under CI" is `Lock.underCi`: the build variable `CI` (`-d CI=on|off`). Since 0.11 (Xake 4.0)
the environment variable `CI` that GitHub Actions, GitLab CI and Azure Pipelines set counts only
when the script says so, and the same holds for every variable below that a runner sets:

```fsharp
xakeScript {
    var "CI" [Env "CI"]                              // the runner's CI flag
    var "XAKE_CSC_SERVER" [Env "XAKE_CSC_SERVER"]    // the server switch of the YAML below
    var "NUGET_PACKAGES" [Env "NUGET_PACKAGES"; Default ".nuget/packages"]
    ...
}
```

Or import the libraries' schemas and override the fields:
`varschema { HermeticVars.Default with CI = Var.string(envVar = "CI") |> withDefault "off" }`. `-d CI=off`
opts out (records as a developer machine would), and `nofailonerror` does not soften it. Off
CI a missing lock is still recorded and compiled.

Two more guards stay useful as extra safety:

| Guard | Covers | Cost |
|---|---|---|
| run `check-locks` before `build` | composed locks (`Lock.verify` fails on a missing lock naming it and `Lock.record`) and imported ones | composed: free; imported: an msbuild import |
| the import as `update-locks`, not as a file rule (B) | imported locks: a missing lock fails `build` itself | none |
| `git status --porcelain locks/` after the build | anything that wrote a lock (e.g. a run with `-d CI=off`) | none; a safety net |

Command-line targets run one after another, and a failure stops the rest, so
`dotnet fsi build.fsx -- -- check-locks build` never reaches `build` when the lock is missing
**(run)**. (Targets joined with `;` in one argument run in parallel; do not join these two.)

### Drift on CI

A stale lock fails `build` (when the target rebuilds, which on a fresh runner it always does:
there is no `.xake`) and `check-locks`, with the diff. Do not cache `.xake` between CI runs:
a fresh database is what makes every target rebuild and every gate run.

### A different SDK on the runner

| Lock's compiler | Runner's SDK differs | Result |
|---|---|---|
| composed, SDK compiler | `global.json` selects another SDK | fails with `~ Compiler.Path: .../sdk/8.0.425/... -> .../sdk/10.0.401/...` and `~ Compiler.Version: 4.11.0-3.25569.22 -> 5.9.0-1.26423.113` **(run)** |
| imported, SDK compiler | the SDK is not installed | `'<name>': the lock names the compiler of SDK <v> (<path>), which is not installed; install that SDK or re-import with the installed one` (covered by a test) |
| any entry with a `dotnet-sdk` prerequisite (exact pin at record time) | the SDK is not installed | before anything else: `'<name>': the lock needs the .NET SDK <v> (prerequisite from $(ProjectRoot)/global.json), which is not installed under '<root>'; install it (dotnet-install --version <v> --install-dir <root>)` (covered by a test) |
| toolset (`toolset`, `CSC_TOOLSET`, `FSC_TOOLSET`) | any | the compiler package is restored; the SDK only has to run `dotnet fsi`, and fsc needs a .NET runtime of its own major.minor ([../tasks.md](../tasks.md#fsc)) |

An imported lock also names SDK reference packs and analyzers under `$(DotnetRoot)` (for
`net8.0` and similar targets). Those exist only with the same SDK, so for imported locks the
SDK must match on every machine. Install it from `global.json`. Under `HERMETIC=on` an import
needs an exact pin (`rollForward: disable`), and one of a `netN.0` project that names
`$(DotnetRoot)/packs/` is refused ([hermetic-mode.md](hermetic-mode.md#pending)).

### The compiler server on CI

By default `csc` goes through the Roslyn compiler server, which stays alive up to 10 minutes
after the last compile ([../csc-server.md](../csc-server.md)). It does not change the output.
On an ephemeral hosted runner it costs nothing. On a self-hosted runner or a GitLab shell
executor the process outlives the job. Set `XAKE_CSC_SERVER=off` on CI unless you measured
that the warm server matters. `XAKE_CSC_SERVER` is a build variable (`on`/`off`; the script
takes the environment variable with `var "XAKE_CSC_SERVER" [Env "XAKE_CSC_SERVER"]`, or the
runner passes `-d XAKE_CSC_SERVER=off`); `CSC_SERVER` (`-d CSC_SERVER:off`) wins over it.

### The package cache

What to cache: the NuGet package folder. It holds the build's packages and also the
`Xake`/`Xake.Dotnet` packages `dotnet fsi` restores for `#r "nuget:"`.

| Question | Answer |
|---|---|
| key | hash of `locks/*.json`, `build.fsx`, `global.json`, `nuget.config` |
| fallback key | the OS prefix only: a package folder is append-only and versioned, a stale one is a partial hit |
| on a hit | `Restore.ensure` finds the files, starts no process, no network; the per-file SHA-256 check still runs on every compile |
| on a partial hit | only the missing packages are restored, in one `dotnet restore` |
| a tampered or corrupted cached file | the compile fails with `hash mismatch: <path>: expected <sha256>, got <sha256>`; delete that package directory from the cache |

### GitHub Actions (untested)

```yaml
# .github/workflows/build.yml
name: build
on: [push, pull_request]

jobs:
  build:
    runs-on: ubuntu-latest
    env:
      XAKE_CSC_SERVER: "off"
      DOTNET_NOLOGO: "1"
      DOTNET_CLI_TELEMETRY_OPTOUT: "1"
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          global-json-file: global.json

      - uses: actions/cache@v4
        with:
          path: ~/.nuget/packages
          key: nuget-${{ runner.os }}-${{ hashFiles('locks/*.json', 'build.fsx', 'global.json', '**/nuget.config') }}
          restore-keys: |
            nuget-${{ runner.os }}-

      # fails when a lock is missing or stale; writes nothing
      - run: dotnet fsi build.fsx -- -- check-locks

      - run: dotnet fsi build.fsx -- -- build

      # the build must not have created or changed a lock
      - name: locks unchanged
        run: |
          if [ -n "$(git status --porcelain -- locks)" ]; then
            git status --porcelain -- locks
            echo "the build wrote a lock: record it locally and commit it"
            exit 1
          fi
```

Private feeds: declare them in the repository's `nuget.config` and pass the credential as an
environment variable NuGet reads, e.g. `NuGetPackageSourceCredentials_MyFeed:
"Username=ci;Password=${{ secrets.FEED_TOKEN }}"` **(untested)**. `setup-dotnet`'s own
`cache: true` keys on `packages.lock.json` files and does not apply here.

### GitLab CI (untested)

GitLab caches only paths inside the project directory, so point the package folder there with
`NUGET_PACKAGES`. Everything (the lock's `$(NuGetPackageRoot)`, the restores, `dotnet fsi`)
follows it.

```yaml
# .gitlab-ci.yml
build:
  image: mcr.microsoft.com/dotnet/sdk:8.0.425     # the version in global.json
  variables:
    NUGET_PACKAGES: "$CI_PROJECT_DIR/.nuget/packages"
    XAKE_CSC_SERVER: "off"
    DOTNET_NOLOGO: "1"
  cache:
    key:
      files:                                       # at most two files
        - global.json
        - locks/app.json
      prefix: nuget
    fallback_keys:
      - nuget-default
    paths:
      - .nuget/packages/
  script:
    - dotnet fsi build.fsx -- -- check-locks
    - dotnet fsi build.fsx -- -- build
    - test -z "$(git status --porcelain -- locks)" || { git status --porcelain -- locks; echo "the build wrote a lock"; exit 1; }
```

`cache:key:files` takes at most two files; pick the lock that changes most, or accept a key on
`global.json` alone, since a stale package folder is only a partial hit. The image tag must
match `global.json` exactly when it pins with `rollForward: "disable"`. Add `.nuget/` to
`.gitignore`.

## E. Release build

A release build is scenario D plus four steps. Each has its own page; the guide has a short
run example of each ([../hermetic-guide.md](../hermetic-guide.md), sections 8 to 10).

**SBOM.** `Sbom.forAssembly cacheRoot entry assemblyPath` builds a CycloneDX 1.6 document from
the lock entry alone: every package of the restore graph, the referenced files under their
package with SHA-256, compiler, SDK and analyzers under `formulation`. `cacheRoot` is the
package folder (supplier and license come from the nuspecs there): `Roots.nugetRoot ()`, or
`Restore.packageRoot options` when you restore into your own folder. A composed lock has no
package graph, so its SBOM has no package components. For a nupkg, `Sbom.forPackage` (restore
scope) and `Sbom.forPackageScoped` (what the customer receives), checked by
`Sbom.checkPackageScope`. The output is deterministic. See [nuget-sbom.md](nuget-sbom.md).

**Verify.** `Verify.authenticodeHash` is equal for a signed file and its unsigned build;
`Verify.compare` and `Verify.verdict` name the differing fields. Use it to show that a shipped
binary is the lock-built one. Byte identity needs the same checkout path (csc embeds absolute
source paths in the PDB) or a `/pathmap`. See [verify.md](verify.md).

**Version.** The build's version comes from the script, not from a new import: the lock records
the prefix and a token, `Locks.Settings.VersionSuffixes` gives the suffix per project group
(an empty suffix for the prefix alone), `Locks.versionOf` the package version. See
[versioning.md](versioning.md).

**Pack.** `Pack.nupkg` and `Pack.zip` write deterministic archives (sorted entries,
1980-01-01, or the build variable `SOURCE_DATE_EPOCH` through `Pack.Options.current ()`, content-derived ids). See [pack.md](pack.md).

**Sign.** `sign {}` is a delegated rule with a pluggable signer; the package ships only
`Sign.fakeSigner`. `Sign.verifySameImage` ties a signed file back to its input. See
[signing.md](signing.md).

Artifacts to keep with a release: the tagged commit (it holds the locks), the locks themselves
as build artifacts, the per-assembly and per-package SBOMs, the unsigned outputs with their
`Verify.authenticodeHash`, and the build log.

## F. Offline and air-gapped

The lock fixes every package by id, version and hash, so an offline build needs only a
pre-populated package folder.

1. On a connected machine, fill a folder from the locks. Either build with the script variable
   (`var "NUGET_PACKAGES" ".nuget/packages"`, or `-d NUGET_PACKAGES=<dir>`), or with
   `NUGET_PACKAGES=/path/pkgs dotnet fsi build.fsx -- -- build`, or a `restore` target with
   `Restore.into` and `Lock.restore` (C). With `HERMETIC=on` the locks name nothing else, so the
   folder plus the pinned SDK is the whole input. Include the `Xake` packages: `dotnet fsi` needs them
   too, and they land in the same folder when `NUGET_PACKAGES` points there.
2. Move the folder to the offline machine.
3. Build with the same folder, and with fetching off so nothing tries the network:
   `-d NUGET_FETCH=off` for the whole build (the base's downloads and every lock's restore), or
   `nofetch` after `lock` in a `csc {}` / `fsc {}` block for one target; or, for an imported
   lock compiled through `compileWith`:

```fsharp
let! options = Restore.into ".packages"
let! lock = Lock.loadWith (Roots.packageRootOverride (Restore.packageRoot options)) "locks/hello.json"
let entry = Lock.entryFor "netstandard2.0" "Hello" lock
do! Lock.compileWith { Lock.Options.Default with Restore = { options with Enabled = false } } entry
```

With a package missing, the build fails before the compiler runs (covered by
`RestoreTests`):

```
[WARN] N package(s) named by the lock are not in '<folder>' and fetching is off (nofetch / NUGET_FETCH=off): <id> <version>, ...
[ERROR] ('<name>') hash mismatch:
<folder>/<id>/<version>/.../X.dll: expected <sha256>, got missing
```

What breaks offline:

| Piece | Why |
|---|---|
| `Project.import`, imported `check-locks` | msbuild restores the project from the feeds |
| `csc { toolset }` / `CSC_TOOLSET` on a folder without the package | resolved before any lock; with `NUGET_FETCH=off` it fails naming the package instead of restoring (`nofetch` does not reach it) |
| composed reference assemblies missing | resolved before any lock; with `NUGET_FETCH=off` the build fails naming the package and saying fetching is off |
| `csc { lock }` without `nofetch` or `NUGET_FETCH=off` | fetches what the folder lacks; add either (or use an offline NuGet config) |
| `dotnet fsi` `#r "nuget:"` | needs `Xake` and `Xake.Dotnet` in the folder |

## G. Troubleshooting

| Message | Cause | Action |
|---|---|---|
| `'<name>': the resolved compilation differs from the lock '<path>':` + diff lines | settings, a mask or a listed source, the compiler or the SDK changed | review the diff; `update-locks` and commit, or revert the change |
| `<path> is stale:` (your `check-locks`) | the same, found without compiling | the same |
| `Neither rule nor file is found for '<root>/locks/<x>.json'` | the lock is not committed, or the path is wrong | record it locally (`build` or `update-locks`) and commit it |
| `'<name>': the lock '<path>' is not there. Under CI a lock is never recorded: ...` | the build runs under CI (`-d CI=on`, or `var "CI" [Env "CI"]` and the runner's `CI`) and the lock is not committed | record the lock on a developer machine (`update-locks` or a first build) and commit it; `-d CI=off` forces the developer behaviour |
| `('<name>') hash mismatch:` / `<path>: expected <a>, got <b>` | a file on disk is not the recorded one: a different package build, a corrupted cache, a rebuilt reference | delete that package directory and rebuild; for a reference your script builds, see the guide |
| `... expected <sha256>, got missing` for many files | fetching off (`nofetch`), or the lock was read against another package folder than the one restored into | use one folder for `Lock.loadWith` and `Restore` (C), or `NUGET_PACKAGES` |
| `('<name>') restoring the packages the lock names failed:` + `<id> <v>: not restored (expected it at '<dir>')` | the restore ran but did not deliver | check the feed in `nuget.config`; NuGet's output is in the log at verbose level |
| `<id> <v>: expected sha512 <a>, got <b>` | the feed served a different nupkg than the one recorded | a republished package: find out why before re-importing |
| `the import needs MSBuild 17.10 or later (.NET SDK 8.0.300+, or any 9.x/10.x SDK); found <msbuild> (SDK <sdk>): ...` | an import (`Import.record`, `Import.descriptions`, `Project.import`) on an SDK older than 8.0.300: msbuild lacks `-getResultOutputFile` | raise the pin in `global.json`, or install SDK 8.0.300 or later ([description.md](description.md#what-an-import-needs-and-how-it-fails)) |
| `Exiting due to FailOnError set on '<project or import.sln>'` + `<project> : error <CODE>: <text>` lines | an import's restore or evaluation failed (NU1008 central versions, NU1605 downgrade, NU1301 feed, ...) | fix what the first errors name; every error line is in the log at Error |
| `restoring N package(s) into '<folder>' failed with exit code <n> (see '<project>'): <ids>` | `dotnet restore` failed: feed unreachable, credentials, package absent | fix the source or credentials; re-run the left `restore.csproj` by hand to see NuGet's message |
| `N package(s) named by the lock are not in '<folder>' and fetching is off (nofetch / NUGET_FETCH=off)` (warning) | `nofetch`, or `Restore.Options.Enabled = false` | pre-populate the folder, or allow fetching |
| `'<name>': the lock needs the .NET SDK <v> (prerequisite from <pin>), which is not installed under '<root>'; install it (...)` | the entry's `dotnet-sdk` prerequisite is not met | run the `dotnet-install` command from the message |
| `'<name>': the lock names the compiler of SDK <v> (<path>), which is not installed; install that SDK or re-import with the installed one` | imported lock, other SDK on this machine | install the SDK from `global.json` |
| `'<name>': the compiler <path> is not available and restoring <id> <v> did not provide it` | a toolset compiler the restore could not provide | check the feed; delete a partial package folder |
| `toolset <id> <v>: the package folder <dir> has no compiler at <path> (a partial restore? ...)` | composed `toolset`, broken package directory | delete `<dir>` and rebuild |
| `'<name>': the compiler <path> named by the lock is not installed` / `... does not exist` | a compiler path outside the SDK's `sdk/` or anywhere else | re-import or re-record on this machine |
| `~ Compiler.Path: .../sdk/<a>/... -> .../sdk/<b>/...` in a drift | composed lock, the SDK changed | pin `global.json`, or use `CSC_TOOLSET` and re-record |
| `'<name>': csc needs a target framework: set targetfwk in the csc block or the NETFX-TARGET script variable ...` | composed block without `targetfwk` | add it |
| `reference assemblies for '<moniker>' are not available: failed to restore package ...` | composed block, reference assemblies could not be restored | check that `nuget.org` (or a mirror in the user-level NuGet config) is reachable |
| `'<name>': the lock needs $(SourceRevisionId) but no git repository was found ...` | compiling an imported SourceLink lock outside a checkout | build in a git checkout |
| `project '<name>' is in the lock for N frameworks (...); ask for one with Lock.entryFor` | multi-framework lock | `Lock.entryFor framework name` |
| `A compatible .NET SDK was not found. Requested SDK version: <v>` (from `dotnet`, before Xake) | `global.json` pins an SDK the machine lacks | install it (`setup-dotnet` with `global-json-file`, the matching image tag) |
| `the SDK is not pinned (...) -- the lock's compiler (...) will drift ...` (import warning) | no exact pin | `global.json` with `rollForward: "disable"` |
| `'<name>': depends on the .NET SDK <v> but global.json does not pin it exactly; ...` (recording warning) | the entry names the SDK, no exact pin, so no prerequisite | `global.json` with `"version": "<v>", "rollForward": "disable"`, then re-record |

More messages: [../hermetic-guide.md](../hermetic-guide.md#troubleshooting).

## Gaps

What the product does not do yet.

- **Only `Sign.fakeSigner` ships.** A real signer (Azure Trusted Signing, a certificate store) is the
  user's to provide ([signing.md](signing.md#4-out-of-scope-now-what-the-user-must-provide)).
- **Only what the compiler reads is restored**, not the whole package graph, so publishing or running tests from the
  restored folder needs a `Restore.download` of the rest ([restore.md](restore.md#left-open)).
- **The CI workflows above have not run.** Nothing in this repository runs a hermetic build on GitHub Actions or
  GitLab CI yet; the first real run is the proof.
