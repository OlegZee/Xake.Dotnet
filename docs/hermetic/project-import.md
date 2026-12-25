# `Project.import`: the older import

Legacy: use `Import.record` for project files ([the guide, section 2](../hermetic-guide.md#2-a-solution-of-project-files)).
`Project.import` still works, and its locks (`"Format": 1`, `"Legacy": "Project.import"`) are read. It writes one lock for
many projects, and a build from it needs the hand-written rules below. The build does not notice a changed project
file: run the import again, or a `check-locks`.

## Importing

For an existing `.csproj` or `.fsproj`, do not rewrite it as `csc {}`/`fsc {}` settings. Import
it: `Project.import`
asks msbuild, once, what it would hand the compiler (a design-time build: the compiler reports
its command line instead of running) and writes that into a lock. C# and F# projects are
imported the same way and may share one lock; an fsproj's entry is an F# entry (`"Tool": "fsc"`,
the SDK's `fsc.dll`), and `Lock.compile` replays it with `Fsc.run`. A C# library and an F#
application referencing it, imported and compiled from the lock, are byte-identical to `dotnet
build` into the same intermediate directory (`src/hermetic.tests/FsprojImportTests.fs`).

Wire the import as a deliberate update target, and read the committed lock as a plain file.
The lock is reviewed and committed like source; `update-locks` is the only thing that writes it:

```fsharp
let lockPath = "locks/hello.json"

let importInto (output: string) = recipe {
    let! options = getCtxOptions ()
    do! Project.import {
        Project.ImportOptions.Default with
            Projects = [ "src/Hello/Hello.csproj" ]
            Frameworks = [ "netstandard2.0"; "net472" ]
            Output = System.IO.Path.Combine (options.ProjectRoot, output) }
}

do xakeScript {
    "update-locks" => importInto lockPath
}
```

Run `dotnet fsi build.fsx -- -- update-locks`, review the lock diff, commit it. `Output` is made
absolute because `Project.import` writes it as given, relative to the process's current
directory. Building from the committed lock is below; a `check-locks` that compares a fresh
import with the committed lock, and the CI wiring, are in
the next sections.

`ImportOptions`:

| Field | Meaning | Default |
|---|---|---|
| `Projects` | project files; all land in one lock | `[]` (an error) |
| `Frameworks` | target frameworks; one entry per (project, framework) the project declares | `[]` (an error) |
| `Configuration` | msbuild configuration | `"Release"` |
| `Properties` | extra msbuild properties, for example `["Brand", "Acme"]` | `[]` |
| `Variant` | names the `obj/xake/<framework>/<variant>/` subtree; give each property set its own | `""` |
| `Output` | the lock file to write | `""` |
| `Roots` | extra `("$(Name)", path)` roots for sibling repositories | `[]` |

The import can also be the recipe of a file rule over the lock (`"locks/hello.json" ..> recipe {
let! lockFile = getTargetFile () ... }`), so msbuild runs when a project file, an imported msbuild
file or the git commit changes. **Warning:** the lock is then a build product. On a fresh clone
there is no `.xake` database, the rule runs again and overwrites the committed lock, on CI
included, and it re-imports after every commit. Use it only for a lock that is not committed.

A frameworks list may name frameworks some projects do not target; those are skipped with a
message.

An entry whose compiler or analyzers come from the SDK (`$(DotnetRoot)/sdk/<v>/`) records the
SDK as a prerequisite when `global.json` pins it exactly, and otherwise the import
warns:

```
[MSG] warning: 'Hello': depends on the .NET SDK 10.0.401 but global.json does not pin it exactly; the lock will only build where that SDK is installed
```

A project that takes its compiler from a package (`Microsoft.Net.Compilers.Toolset` for C#,
`Xake.FSharp.Compiler` for F#, as a `PackageReference`) needs no SDK prerequisite for it. The import
takes the compiler from the project; `CSC_TOOLSET` and `FSC_TOOLSET` do not apply to it. Unpinned, it gets the older warning `the SDK is not pinned (...) -- the lock's
compiler (...) will drift with every SDK the machine picks`.

Several variants of the same projects (brands, editions) are several locks: one import target
each, with its own `Properties`, `Variant` and `Output`. See the `ImportOptions` reference in
[lock.md](lock.md#where-a-lockentry-comes-from).

A project reference into a sibling checkout needs an extra root, or its paths land in the lock
untokenized:

```fsharp
Roots = [ "$(OtherRepoRoot)", "../other-repo" ]      // relative to the project root
```

A script that reads such a lock passes the same roots: `Lock.loadWith roots path`.
**(untested)**

## Building from the lock

`Lock.build` is for compilations composed in the script. An imported lock is replayed entry by
entry with `Lock.compile`, which restores what is missing, resolves the commit token, and runs
the compiler with exactly the recorded command line. No msbuild runs.

The smallest form, compiling every entry (this was run):

```fsharp
"build" => recipe {
    let! lock = Lock.load "locks/hello.json"
    for entry in lock.Entries do
        do! Lock.compile entry
}
```

`Lock.load` reads the committed lock and depends on the file; a missing lock fails with
`Neither rule nor file is found`, so run `update-locks` first.
Each assembly is written where msbuild's compiler would write it, the `/out:` of the entry
(under `obj/xake/<framework>/` for an import).

With project references between the imported projects, use one file rule per output instead. A
project reference in the lock has no hash and points at the path msbuild would have built it
at; map it to the path your rule builds it at, `need` that first, then compile. This is the
pattern of the maintainers' repo-a script **(untested here)**:

```fsharp
target "src/(proj:*)/obj/xake/(fwk:*)/(brand:*)/(name:*).dll" {
    let! m = getRuleMatches()
    let fwk, brand, name = m.["fwk"], m.["brand"], m.["name"]
    let! options = getCtxOptions()
    let relative (p: string) = System.IO.Path.GetRelativePath (options.ProjectRoot, p)

    let! lock = Lock.load $"locks/%s{brand}.json"
    let entry = Lock.entryFor fwk name lock

    // the output of another entry of the same lock, by project file name
    let outputOf (refPath: string) =
        (Lock.entryFor fwk (System.IO.Path.GetFileNameWithoutExtension refPath) lock).Output
        |> Option.defaultWith (fun () -> failwithf "'%s' has no /out: in the lock" refPath)

    let unbuilt =
        entry.Dependencies.References
        |> List.filter (fun r -> r.Sha256 = "")
        |> List.map (fun r -> r.Path) |> Set.ofList
    let mapped = entry |> Lock.mapPaths (fun p -> if unbuilt.Contains p then outputOf p else p)

    do! need (unbuilt |> Set.toList |> List.map (outputOf >> relative))
    do! Lock.compile mapped
}
```

`Lock.entryFor framework name` is the unambiguous lookup; `Lock.entry name` fails when a name
exists for several frameworks. Caution: keying the remap on an empty hash breaks when a stale
`bin/Release` output existed at import time (it gets hashed). Keying it on "the file name is
another entry of the same framework" is more robust.

## In more detail

### What the lock records

`Project.import` runs one restore per project and one design-time build per framework (the
compiler reports its command line instead of running), and writes one lock for the whole
project set ([lock.md](lock.md)). Per entry, i.e. per (project, framework):

| Section | Content |
|---|---|
| `Compilation` | msbuild's exact command line, split into options, defines, sources; generated files (`AssemblyInfo.cs`, ...) with their content; resx pairs |
| `Dependencies.Compiler` | the compiler msbuild would run, path, SHA-256, version |
| `Dependencies.References`, `Analyzers` | every file, with SHA-256 (project references have an empty hash) |
| `Dependencies.Packages` | the restore graph from `project.assets.json`: id, version, nupkg sha512 from the cache, direct or transitive, edges |
| `Evaluation` | project file, imported msbuild files with SHA-256, `Sdk` (the SDK that evaluated it), `SdkPin` (from `global.json`), a few properties |

An entry whose compiler or analyzers come from the SDK gets the SDK as a prerequisite
(`Dependencies.Prerequisites`) when `global.json` pins it exactly; otherwise the import warns
`'<name>': depends on the .NET SDK <v> but global.json does not pin it exactly; the lock will
only build where that SDK is installed`. A toolset project that is not pinned gets `the SDK is
not pinned (...) -- the lock's compiler (...) will drift with every SDK the machine picks`.

### Two ways to wire the import

**As a file rule over the lock** (the guide's and `import.fsx`'s pattern):

```fsharp
"locks/hello.json" ..> recipe {
    let! lockFile = getTargetFile ()
    do! Project.import {
        Project.ImportOptions.Default with
            Projects = [ "src/Hello/Hello.csproj" ]
            Frameworks = [ "netstandard2.0" ]
            Output = File.getSysFileName lockFile }
}
```

Locally this is convenient: the import re-runs when a project file, an imported msbuild file or
the git commit changes (`Project.import` `needFiles` `HEAD` and its ref file). But the lock is
then a build product. On a fresh clone there is no `.xake` database, the rule reports "Not built
yet", and the import **runs again and overwrites the committed lock** **(run)**: on CI that
means msbuild, a NuGet restore, and a build from a lock nobody reviewed. It also re-imports
after every commit.

**As a deliberate update target** (recommended once the lock is committed). No rule produces
the lock, so the build reads it as a plain file, and a missing lock fails with
`Neither rule nor file is found for '<path>/locks/hello.json'`, exit code 2 **(run)**:

```fsharp
let lockPath = "locks/hello.json"

let importInto (output: string) = recipe {
    let! options = getCtxOptions ()
    do! Project.import {
        Project.ImportOptions.Default with
            Projects = [ "src/Hello/Hello.csproj" ]
            Frameworks = [ "netstandard2.0" ]
            Output = System.IO.Path.Combine (options.ProjectRoot, output) }
}

do xakeScript {
    rules [
        // the only place that writes the lock: run it, review the diff, commit
        "update-locks" => importInto lockPath

        // compares a fresh import with the committed lock; writes only under obj/
        "check-locks" => recipe {
            let fresh = "obj/xake/check/hello.json"
            do! importInto fresh
            let! options = getCtxOptions ()
            let! roots = Roots.current
            let read (p: string) = Lock.read roots (System.IO.Path.Combine (options.ProjectRoot, p))
            let committed, current = read lockPath, read fresh
            let key (e: Lock.Entry) = e.Name, e.Framework
            let diffs =
                [ for e in current.Entries do
                    match committed.Entries |> List.tryFind (fun c -> key c = key e) with
                    | Some c -> for d in Lock.diff c e -> sprintf "%s (%s): %s" e.Name e.Framework d
                    | None -> yield sprintf "+ entry %s (%s)" e.Name e.Framework
                  for c in committed.Entries do
                    if not (current.Entries |> List.exists (fun e -> key e = key c)) then
                        yield sprintf "- entry %s (%s)" c.Name c.Framework ]
            if not (List.isEmpty diffs) then
                failwithf "%s is stale; run update-locks and commit:\n%s" lockPath (String.concat "\n" diffs)
        }

        "build" => recipe {
            let! lock = Lock.load lockPath
            for entry in lock.Entries do
                do! Lock.compile entry
        }
    ]
}
```

(run) for all three targets. `Output` is made absolute because `Project.import` writes it as
given, relative to the process's current directory. Adding a `PackageReference` and running
`check-locks` gave:

```
[ERROR] Error 'locks/hello.json is stale; run update-locks and commit:
Hello (netstandard2.0): - Reference /Users/olegz/.nuget/packages/system.buffers/4.5.1/ref/netstandard2.0/System.Buffers.dll
Hello (netstandard2.0): + Reference /Users/olegz/.nuget/packages/system.buffers/4.6.0/lib/netstandard2.0/System.Buffers.dll
Hello (netstandard2.0): ~ Import /private/tmp/xake-imp2/src/Hello/Hello.csproj: a206...fefe -> 0b73...fa1e
Hello (netstandard2.0): ~ Package System.Buffers: 4.5.1 -> 4.6.0'.
```

`check-locks` for an imported lock runs msbuild and a restore, so it needs the SDK and the
feeds. `build` needs neither msbuild nor the project's own restore.

### When to re-import

Run `update-locks` after a change to a project file, `Directory.Build.props`/`.targets`,
`Directory.Packages.props`, a package version, `global.json` (a new SDK means a new compiler),
or the framework list. Files the import read are listed under `Evaluation.Imports`; a change to
any of them shows in `check-locks` as `~ Import <path>`.

A new build number is not a reason: with `Import.RecordOptions.VersionToken` the lock holds the
version as a token and the build supplies the suffix ([versioning.md](versioning.md)). A new
`VersionPrefix` is (it is in `Directory.Build.props`).

### Projects that reference each other

`build` above compiles entries in lock order. With `ProjectReference`s, a reference in the lock
has no hash and points at the path msbuild would have built it at. Use one file rule per
output and map the reference to the other entry's `/out:`: the rule in
["Building from the lock"](#building-from-the-lock) (run by the maintainers on a
three-project library repository, 36/36 byte-identical).
