# Brief: `Solution`, paths that read as paths

Status: decided and implemented, 2026-12-28; parts 3 and 4 were replaced the same day, see "One rule" at the end. Changes the API of 5.2.0 (`../solution-api/`, `../solution-layouts/`).

## What a `Solution` is for

Projects that reference each other, and one answer to where each of them has its files. To compile a project one has to know where
a neighbour's assembly is, which project makes it, and where its compile is recorded; no project can answer that itself. The docs do
not say this today. The guide and `hermetic/lock.md` start with it.

## Problem

After a consumer's script (about 100 projects, 3 variants, 2 groups of projects over each) moved to 5.2.0:

```fsharp
Outputs = "out/(configuration:{Debug,Release})/(framework:*)"
```

1. The path is a rule pattern. One has to know Xake's groups to read where a file goes.
2. The script still has functions of its own for the same paths, since the library fills a pattern in but does not show how.
3. The documented form for variants, `brands |> List.collect (solutionOf >> Solution.rules)`, makes 5 rules for each: 45 rules
   where 7 patterns do.
4. Four words for one thing: `Runs`, `deploy`, run folder, and `publish` in .NET.

## Decided by the owner (2026-12-28)

Plain substitution in the paths; the variants stay in the script, one rule per pattern; `publish`; the path functions of a script go;
a breaking change is acceptable.

## Design

```fsharp
let solution brand = {
    Solution.Default with
        Projects = [ "src/*/*.csproj"; "src/*/*.fsproj"; "!src/Old/*" ]
        Lock     = $"locks/{brand}/$(project)/$(configuration).json"
        Output   = $"out/{brand}/$(configuration)/$(framework)"
        Publish  = $"publish/{brand}/$(configuration)/$(framework)/$(project)" }
```

| 5.2.0 | New | |
|---|---|---|
| `Locks = "locks/(project:*)/(configuration:*).json"` | `Lock = "locks/$(project)/$(configuration).json"` | `{brand}` is F#'s, `$(...)` the library's |
| `Outputs` | `Output` | `$(project)` stays optional |
| `Runs`, `RunMode` | `Publish`, `PublishMode` | default `publish/$(configuration)/$(framework)/$(project)` |
| `Projects = !! "a" + !! "b" -- "c"` | `Projects = [ "a"; "b"; "!c" ]` | as `sources` of a description |
| the pattern's own `{Debug,Release}` | `Configurations = [ "Debug"; "Release" ]` | the default; a new field |
| `Settings`, `References` | the same | |

### 1. `$(name)`

`$(project)`, `$(configuration)`, `$(framework)`, the spelling of the locks and of msbuild. The library makes a path of it with values and a
rule's mask with groups. Both mistakes stop the script when it starts:

```
Solution.Output = "out/$(cfg)/$(framework)": unknown name $(cfg); a path knows $(project), $(configuration) and $(framework)
Solution.Output = "out/(configuration:*)/$(framework)": write $(configuration) instead of the group (configuration:..)
```

The old groups are not accepted beside the new names: two spellings of one thing. In `Projects` a path may start with a root of `Settings`
(`$(Sibling)/src/*/*.csproj`), which a fileset cannot say.

### 2. One variant, as before

```fsharp
command "update-locks" { do! Solution.lock main "Release" }
command "build"        { do! Solution.build main "Release" }
command "publish"      { do! Solution.publish main "Release" }      // was deploy
rules (Solution.rules main)
```

### 3. Several variants: one rule per kind of file

```fsharp
let variants = Map [ for b in [ "acme"; "globex" ] -> b, solution b ]
let files = Solution.patterns (solution "(brand:{acme,globex})")    // the same function, the variant as a group

let variant = recipe { let! m = matched in return variants[m["brand"]] }
rules [
    files.Assembly  ..> recipe { let! s = variant in do! Solution.compile s }
    files.Docs      ..> recipe { let! s = variant in do! Solution.doc s }
    files.Satellite ..> recipe { let! s = variant in do! Solution.satellite s SatelliteInputs.Default }
    files.Publish   ..> recipe { let! s = variant in do! Solution.publishFolder s }     // was runFolder
]
```

`Solution.patterns` gives `out/(brand:{acme,globex})/(configuration:{Debug,Release})/(framework:*)/(file:*).(ext:{dll,exe})` and the like. The
library knows no variants: `brand` is a group of the script's. A script with typed targets hands the text to `Target<...>`.

### 4. A project as one thing

```fsharp
let! p = Solution.project main "App"            // by name; in the solution, then in its References
p.Lock "Release"                                // locks/App/Release.json
p.Output "Release" "net8.0"                     // out/Release/net8.0
p.Publish "Release" "net8.0"
p.File; p.Folder                                // the project file or description, and its folder
p.Assembly; p.Frameworks                        // from the description, else from a lock; the target depends on what was read
```

The same type is the answer to the other two questions:

| | 5.2.0 | New |
|---|---|---|
| whose is the target of this rule | `Solution.project s` | `Solution.target s`: `{ Project; Configuration; Framework }` |
| who builds this file | `Solution.projectOf s { ... }` gives a name and a lock | the same call gives the project |
| the project named so | none | `Solution.project s "App"` |

Outside a recipe (a table, a pure helper) a path is filled in without reading a file:

```fsharp
Solution.path main.Output { Project = "App"; Configuration = "Release"; Framework = "net8.0" }      // out/Release/net8.0
```

### 5. An import of the script's own

```fsharp
let! options = Solution.importOptions main                                  // LockOf, OutOf, Roots, Configurations
let! _ = Import.record { options with Properties = [ "Brand", "Acme" ]; VersionToken = true } files
```

Not `Import.record` with a solution inside: some of its fields would then be ignored without a word. `Solution.paths` goes; `importOptions`,
`project` and `path` do what it did.

### 6. `publish`

One word in `Solution`, the messages and the docs. The docs say how it differs from `dotnet publish`: the folder is nearer to `bin`, it has the
pdb and xml files. `Locks.runFolder` and the module `RunFolder` keep their names: scripts without a `Solution` use them. The manifest stays
`.xake-run.txt`, so an existing folder is not placed again.

### 7. Beside it

- `check` warns of a lock under `Lock` whose project is gone from `Projects`.
- A configuration that is not in `Configurations` fails with the list.

## Version

5.3.0 with a table of what to change. The major follows the engine (5 is Xake 5), so a 6.0 would say something else. 5.2.0 has been out for two
days. The locks do not change, and a script without `Solution` does not either. A script on 5.2.0 fails to compile at the renamed fields,
not later.

## What is given up

- `Projects` is no longer a `Fileset`: no base directory and no options of one.
- A script on 5.2.0 changes once more.
- Few lines are saved: the consumer's script stays about as long. What is gained is one place that says where files are, readable without
  Xake's patterns.

## Checked with a prototype

About 25 lines over the published 5.2.0: `$(...)` to paths and masks, both errors, `Projects` with an exclude, two variants with one rule per kind of
file, `update-locks`, `check`, `build` and a publish folder. Not tried: a root in `Projects`, `References`, typed targets.

## Decisions (owner, 2026-12-28: all as proposed)

1. `$(configuration)`, not `$cfg`: it ends visibly (`$(project).json`) and is what the locks have.
2. `Configurations`, default Debug and Release. A script with another configuration has to name it.
3. 5.3.0, the old groups refused with a hint.

## Order

1. The record, `$(name)`, `Configurations`, `publish`. 2. `patterns`. 3. `Project`, `target`, `path`, `importOptions`. 4. The docs, from "what it is for".
5. `5.3.0-preview.1`; the consumer's script and `build.fsc.fsx` on it.

## One rule (owner, 2026-12-28, after a trial of the above)

"There must be a minimal number of rules. We avoid individual rules." The trial had 8 for 9 solutions, each said only which solution to call.

- **`Solution.rules solutions`** makes one rule. Its pattern is an alternation of the masks of all solutions and kinds of file,
  `{out/acme/{Debug,Release}/*/*.{dll,exe},...}`; the recipe takes the solution and the values from the path (`Path.matchGroups`). An alternation cannot
  start outside the project root (`../`, `/`), so each such place gets a rule of its own.
- Not a condition rule (`..?>`): its condition does not know the project root.
- **`Solution.make solutions`** is that recipe, for a rule of the script's own over one file. `patterns`, `target`, `compile`, `doc`, `satellite` and
  `publishFolder` are gone.
- **`Satellites: SolutionProject -> string -> Recipe<_, SatelliteInputs>`** in place of a satellite rule.
- **`Solution.project solution "Release" "App"`**: with a configuration, as every other call. It used to read the lock of the first configuration, so that a
  packaging of Release depended on the Debug locks of all projects. The paths read nothing now; `p.Info` is a recipe and reads one lock.
- **`Solution.projects`**; a target that lists them depends on the list of files, on no lock.
- `importOptions` takes the place of descriptions from the mask of `Projects`.
- The text of a path is escaped: `(x86)` in it needs no backslash, and there is no group of the script's own in it any more.
