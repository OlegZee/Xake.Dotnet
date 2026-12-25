# Brief: `Solution`, one description of a locked build

Status: decided and implemented, 2026-12-25.

## Problem

```fsharp
let lockOf name cfg = $"locks/{name}/{cfg}.json"
let outOf cfg fwk name = $"out/{cfg}/{fwk}/{name}"
command "build" { do! Locks.needAll descriptions "Release" lockOf outOf }
"run/(cfg:*)/(fwk:*)/(name:*)/.xake-run.txt" ..> recipe {
    let! m = matched
    do! Locks.runFolderWith [] RunFolder.Clone lockOf outOf m["cfg"] m["fwk"] m["name"] }
```

- One fact, where the files go, is said three times: in `lockOf`, in `outOf` and in the rule's pattern.
- Positional strings: `lockOf name cfg` but `outOf cfg fwk name`. A swap compiles.
- `extraRoots` goes to every function, so each has a twin `...With`.
- Two lists of the same projects: project files for the import, `xake.project.json` files for the build.
- Two scripts for one job: `Import.record` + a check inside the build, or `Locks.generate` + `xake.fingerprints`.

## Design

```fsharp
let solution = {
    Solution.Default with
        Projects = !! "src/*/*.csproj" + !! "src/*/*.fsproj"
        Locks    = "locks/(project:*)/(configuration:*).json"
        Outputs  = "out/(configuration:*)/(framework:*)/(project:*)"
        Runs     = "run/(configuration:*)/(framework:*)/(project:*)" }

do xakeScript {
    "main" <== [ "build" ]
    command "update-locks" { do! Solution.lock solution "Release" }
    command "build"        { do! Solution.build solution "Release" }
    command "deploy"       { do! Solution.deploy solution "Release" }
    rules (Solution.rules solution)
}
```

**The record.** A path is a Xake pattern with named groups. The same text is the rule's pattern and makes the path, so
the two cannot differ. The layout is the script's; the values above are also the defaults.

| Field | Meaning | Groups |
|---|---|---|
| `Projects` | project files and `xake.project.json` files, mixed as you like | |
| `Locks` | the lock of a project in a configuration, all its frameworks | `project`, `configuration`; `framework` is an error |
| `Outputs` | the folder an assembly is built into | `project`, `configuration`, `framework` |
| `Runs` | the folder an application runs from | the same three |
| `Settings` | `Locks.Settings`: extra roots, versions, compiler options; its `LockOf` is taken from `Locks` | |

A missing or wrong group fails when the script starts: `Solution.Outputs = "out/(configuration:*)/(framework:*)": the
group (project:*) is missing; without it two builds would write the same file`.

**The verbs.** Each takes the solution and a configuration.

| | Does |
|---|---|
| `lock` | writes the locks: a project file through `Import.record`, a description through `Locks.generate`, referenced projects first |
| `check` | fails when a lock is missing or stale; builds nothing |
| `build` | needs every assembly |
| `deploy` | needs a run folder for each application and test project |
| `rules` | the rules behind them: assemblies (`.dll`, `.exe`), XML docs, run folders |

To change one rule, write it instead of `rules`:

```fsharp
solution.Outputs + "/*.dll" ..> Solution.compile solution
solution.Runs + "/" + RunFolder.Manifest ..> Solution.runFolder solution
```

**Variants** are a function that returns a solution:

```fsharp
let solutionOf brand = { Solution.Default with Projects = ...; Locks = $"locks/{brand}/(project:*)/(configuration:*).json"; ... }
rules (brands |> List.collect (solutionOf >> Solution.rules))
```

**One project by hand** (layouts that a pattern cannot say): a record with names, not positions.

```fsharp
do! Locks.compileFrom { LockFile = "locks/App/Release.json"; Framework = "net8.0"; Settings = Locks.Settings.Default }
```

## What has to change underneath

1. **A lock carries what it was made from, always.** `Locks.generate` writes the description and the referenced
   projects' locks into `Evaluation.Imports`, as the import does for project files. The check in `Locks.compile` runs for
   every lock that has inputs, not for recorded ones only (one condition). `xake.fingerprints` is then not needed for
   locks. The message says "update the locks", not "run the import again".
2. **The build reads locks only.** The projects are `Projects`, their frameworks and output names are in the locks. The
   `xake.project.json` files an import writes beside project files are not needed; `Solution.lock` does not write them.
   Two projects of one name are an error. The folder of the generated sources comes from the lock's path
   (`obj/xake/locks/App/Release/...`), which is unique: two brands over one project would share the folder
   that the description's place gave.
3. **A version changed in a description reaches the lock.** Today `update-locks` keeps the version the lock has: with
   `FSharp.Core` changed from 8.0.100 to 8.0.200 in the description, the lock silently stays at 8.0.100 until
   `LOCK_REFRESH` names the package (5.1.0 too). A version the description names is taken as it says; one it leaves
   open keeps the locked version while that fits (PR #35).

## What stays

`csc { lock }` / `fsc { lock }`; the lock format; `Locks.*` and `Import.record`, which `Solution` is made of. A script with
one flat output folder for all projects cannot name the project from a path, so it keeps the functions. The `...With`
twins and the positional ones are marked obsolete once `Solution` has been used in a release.

## Checked with a prototype

About 100 lines over today's API:

- project files (C#, F#, a reference between them) and descriptions with the same script but for `Projects`;
- the locks of both were byte for byte those of today's scripts; the inputs (point 1) and the folder of the
  generated sources (point 2) now differ;
- build and run after the import's `xake.project.json` files were removed;
- a changed project file and a changed description both stop the build; a new project without a lock is named;
- a clean copy of the descriptions build with `CI=on`; two brands; a pattern without `project`.

The tests add `.exe` of .NET Framework, XML docs and satellites. Not tried: WPF, versions, extra roots, Windows.

## Decisions (owner, 2026-12-25: all as proposed)

1. The name `Solution`. It says what users call it; it is not a `.sln`. Others: `Build`, `LockedBuild`.
2. `rules` in the library besides the explicit lines? Proposed: both. The layout stays in the script either way.
3. Default paths, as above, or `Solution.Default` without a layout, so that every script shows its own?
   Proposed: defaults, and the guide's script writes them out.
4. Point 3 (versions) as a fix of its own, first? Proposed: yes, it is a bug without `Solution` as well.

## Order

1. The version fix. 2. Inputs in generated locks and the common check. 3. `Solution`, with tests in the layouts above.
4. `build.fsc.fsx` on it, the guide's sections 2 and 3 become one. 5. A consumer's script tried on a preview.
