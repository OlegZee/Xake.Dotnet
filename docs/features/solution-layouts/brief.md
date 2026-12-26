# Brief: `Solution` for flat outputs, script variables and several solutions

Status: decided and implemented, 2026-12-26. Continues `../solution-api/brief.md`.

## Problem

A consumer's script (about 100 projects, up to 4 frameworks each, 3 variants, a second group of projects that references the
first) was tried on 5.2.0-preview.2. With a folder per project in its paths, `Solution` built all of a variant: 198 assemblies,
WPF, versions, 90 run folders. With the script's real layout nothing of `Solution` can be used:

1. **One output folder for all projects** (`out/<configuration>/<framework>`) is refused, by `check` too. `../solution-api/brief.md`
   left this layout to the functions; an imported lock records output paths, so changing the layout means recording every
   lock again, and packaging and signing read that folder.
2. **`Settings` is a value**, made when the script starts, while an extra root comes from a script variable
   (`-d SIBLING_ROOT=<path>`), which only a recipe can read.
3. **A second solution cannot see the first**: its assemblies build, its run folders fail with `the referenced project 'Lib' has no lock`.
4. A rule with inputs of its own (translations outside the project) cannot use `Solution`: which project a target belongs to
   is known only inside it.

## Design

```fsharp
let settings = recipe {
    let! sibling = vars.SiblingRoot
    return { Locks.Settings.Default with Roots = [ "$(Sibling)", sibling ] } }

let main = {
    Solution.Default with
        Projects = !! "main/projects/*/xake.project.json"
        Locks    = "main/locks/(project:*)/(configuration:*).json"
        Outputs  = "out/(configuration:*)/(framework:*)"              // 1: no (project:*), all assemblies side by side
        Runs     = "run/(configuration:*)/(framework:*)/(project:*)"
        RunMode  = RunFolder.Link
        Settings = settings }                                         // 2: a recipe

let tools = {
    main with
        Projects   = !! "tools/projects/*/xake.project.json"
        Locks      = "tools/locks/(project:*)/(configuration:*).json"
        Outputs    = "out/(configuration:*)/tools/(framework:*)"
        Runs       = "run/(configuration:*)/tools/(framework:*)/(project:*)"
        References = [ main ] }                                       // 3

rules (List.collect Solution.rules [ main; tools ])
```

### 1. `(project:*)` is optional in `Outputs`

Without it a rule finds the project by configuration, framework and file name: the locks have all three
(`Locks.outputName`). `Locks` and `Runs` keep the group.

- Two projects with one output file fail, in `check`, `build` and the rule:
  `'A' and 'B' both build out/Release/net8.0/Common.dll; add (project:*) to Solution.Outputs, or rename one`.
- A file no lock builds: `no project of the solution builds out/Release/net8.0/X.dll`.
- The target depends on its own lock, not on all of them: the other locks are read for the search only, once per run. Else
  one changed lock would rebuild everything.
- The default keeps the group.

### 2. `Settings: Recipe<ExecContext, Locks.Settings>`

Read inside each target, so a target depends on the variables it used. The three patterns stay values: rules need them at the
start. A fixed value is `recipe { return { ... } }`. This changes a type that is in a preview only; after 5.2.0 it would break scripts.

Not chosen: `Roots` with variables in it, as `Versions` has. It solves the roots only; a throttle or a compiler option from a
variable would need the next field.

### 3. `References: Solution list`

A referenced project that has no lock in this solution is looked up in these, in order; so are its outputs. It concerns run
folders, `deps.json` versions and the locks of descriptions. The rules of a referenced solution are its own:
the script lists both.

### 4. Which project is this target

```fsharp
main.Outputs + "/(culture:*)/*.resources.dll" ..> recipe {
    let! p = Solution.project main                      // { Name; Configuration; Framework; LockFile }
    let! texts = translationsOf p.Name
    do! Solution.satellite main { SatelliteInputs.Default with Resources = texts } }
```

`Solution.project` answers for any target under `Outputs` or `Runs`, in both layouts. `Solution.doc` and `Solution.satellite` join `compile`
and `runFolder`, so every rule of `Solution.rules` can be written out by a script that changes one.

### 5. The same for what works beside the solution

Added after the consumer's script was tried on the four points above (owner, 2026-12-26).

- `Solution.projectOf solution { Configuration; Framework; File }`: the project that builds a file, for a step that puts it into a
  folder of its own (obfuscation, signing). By name, in the solution, then in its `References`.
- `Solution.paths solution`: a recipe that gives `{ LockOf; OutOf; RunOf }`, for `Import.record` and packaging. One recipe, not three
  functions: the lookup in `References` needs the project root. The argument orders are those `Import.RecordOptions` has.

### 6. Small ones

- `RunMode: RunFolder.Mode`, default `Clone` as now. Without copy-on-write (NTFS, ext4) `Clone` copies every file.
- `check` compares the output paths a lock recorded with `Outputs`: `the lock 'locks/App/Release.json' names out/net8.0/Lib/Lib.dll, Solution.Outputs
  puts it in out/Release/net8.0; update the locks`. Now `check` passes and `build` stops later with `Neither rule nor file is found`.
- The docs say that `build` makes the satellites the locks know, not those with inputs of the script.

## Left out

`Solution.lock` with `Properties`, `VersionToken` and the other options of an import. A script that needs them keeps `Import.record`
over the same paths. The consumer would keep it in any case: it records WPF projects after building the others, and reads the
descriptions the import writes. A field can be added after 5.2.0 without breaking a script; which options it takes should come
from a script that needs it.

`needAll`, `runFolder` and the `...With` functions become obsolete only after the consumer has moved.

## What changes for a script on a preview

`Settings = { ... }` becomes `Settings = recipe { return { ... } }`. Nothing else; the locks do not change.

## Tests

Flat outputs: two projects, a satellite, docs, an `.exe`; a clash; a file nobody builds; a changed lock rebuilds its project only. A
root from a variable. Two solutions with a reference: build, run folder, `deps.json`. A rule written out with
`Solution.project`. `check` after a changed `Outputs`. Then `5.2.0-preview.3` and the consumer's script, compared by hashes.

## Decisions (owner, 2026-12-26: both as proposed)

1. `Settings` as a recipe, not roots with variables only.
2. The import options are left for later.
