# .NET tasks

The `csc`, `fsc`, `satellite`, `msbuild`, `resgen` and `resourceset` builders of the `Xake.Dotnet` package, with
the script variables they read. The engine itself (rules, recipes, `sh`, copy and remove tasks,
the variable model) is documented in [Xake's docs](https://github.com/OlegZee/Xake/blob/dev/docs/index.md).

```fsharp
#r "nuget: Xake.Dotnet, 5.2.0"   // brings the Xake package with it

open Xake
open Xake.Dotnet
```

The `csc`, `fsc`, `msbuild`, `resgen` and `resourceset` builders live in `Xake.Dotnet`, which
ships in the same package as the engine:

```fsharp
open Xake
open Xake.Dotnet
```

## csc

With no `out`, the compiler writes to the rule's target file:

```fsharp
"helloworld.exe" ..> csc { src !!"helloworld.cs" }
```

csc writes only the output. An application for `netN.0` (the SDK default) also needs
`<output>.runtimeconfig.json` for `dotnet <output>` to start it; Xake writes it when, and only
when, the rule declares it as a target next to the output:

```fsharp
["hw.dll"; "hw.runtimeconfig.json"] *..> csc { src !!"hw.cs" }   // dotnet hw.dll
```

The content is what `dotnet build` writes. Declaring it makes the compilation an executable
(`target Auto` with a `.dll` output included); it fails for a library target, for a
`netstandard` or .NET Framework target ("'hw.runtimeconfig.json' is declared as a target, but
net-4.6.2 applications do not use one"), and for a name that is not the output's. A single
target, or record syntax with `out` outside a file rule, writes none.

`targetfwk` picks the framework to compile against; it is optional. The first that is set
wins: `targetfwk`, the `NETFX-TARGET` script variable, the .NET framework of the SDK the build
runs on (`net10.0` for SDK 10.0.x, the SDK a `global.json` in or above the project root
selects). A .NET target `netN.0` (`net6.0`, `net8.0`, `net10.0`, also spelled `sdk-net10.0`)
works for any N the SDK knows, and compiles against all of that framework's targeting pack:
the one installed with the SDK (`<dotnet>/packs/Microsoft.NETCore.App.Ref`) when there is
one, else the NuGet package `Microsoft.NETCore.App.Ref` at the version the SDK names for the
framework, restored once into the package cache as `dotnet build` does (the script variable
`NETCORE_REF_VERSION`, a list such as `6.0.36;7.0.20` separated by `;`, `,` or whitespace, pins the
pack of the framework with the same major.minor: it always comes from NuGet at that version, never
from an installed pack, so lock paths are the same on every machine; a framework without an
entry follows the rule above; under `HERMETIC=on` every `netN.0` target used must
have an entry; see [dotnet-build.md](dotnet-build.md)). The example above, on the SDK's own framework,
therefore needs nothing but the SDK.

For a .NET Framework target, on Windows a Framework installation found through the registry
wins; everywhere else -- and as a fallback -- the compiler comes from the .NET SDK and the
reference assemblies from a NuGet package, so a full-framework binary can be built on any OS
with nothing pre-installed beyond the SDK:

```fsharp
"temp/helloworld.exe" ..> csc {
  targetfwk "net-4.6.2"
  src !!"helloworld.cs"
  grefs ["System.dll"]
  define ["TRACE"]
}
```

Every operation of `csc {}`:

| Operation | Argument | Effect |
|---|---|---|
| `out` | `File` | output file (default: the rule's target; the record's `Out` is a `File option`) |
| `target` | `TargetType` | `/target:`; resolved from the output name when left `Auto` |
| `platform` | `TargetPlatform` | `/platform:` (default `AnyCpu`) |
| `targetfwk` | `string` | framework to compile against: `net10.0`, `netstandard2.0`, `net-4.6.2`, ... (default: the `NETFX-TARGET` variable, else the SDK's own .NET framework) |
| `src` | `Fileset` | source files; a file added under a mask reruns the target (`resources` too) |
| `ref` / `refs` / `refif` | `Fileset`; `refs` replaces, `refif` takes `bool * Fileset` | references from files |
| `grefs` | `string list` | framework references by file name (e.g. `["System.dll"]`), resolved against the target framework's reference directory; not needed for a .NET target, whose whole targeting pack is referenced |
| `resources` / `resourceslist` | `ResourceFileset` / list | embedded resources; a `.resx` is compiled to `.resources` first |
| `define` | `string list` | conditional compilation symbols |
| `unsafe` | `bool` | allow unsafe code |
| `args` | `string list` | extra compiler arguments, appended last |
| `nofailonerror` | -- | a compile error does not fail the build |
| `cscpath` | `string` | run this compiler instead of the one the framework provides; overrides `toolset` |
| `toolset` | `string` (version) | take `csc.dll` from `Microsoft.Net.Compilers.Toolset/<version>` in the build's package folder, restoring the package first when it is missing, instead of the SDK's own compiler; overrides the `CSC_TOOLSET` variable |
| `noserver` | -- | compile in a fresh compiler process instead of through the Roslyn compiler server |
| `keepalive` | `int` (seconds) | idle time after which a compiler server this build starts exits (`/keepalive`; Roslyn's default is 600) |
| `throttle` | `Resource * int` | launch the compiler under this resource of the script, that many units per compile, in place of the `CSC_JOBS` limit; taken around the launch only, after every input is built |
| `project` | `string` | compile what a project description (`xake.project.json`) describes; see [description.md](description.md) |
| `resolve` | -- | return the resolved `Csc` instead of compiling; must be the last operation (see below) |

`lock "path"` is not in the table: it comes from the `Xake.Hermetic.Dotnet` assembly of the same
package (`open Xake.Hermetic.Dotnet`) and gates the compilation against a lock file; see
[hermetic/lock.md](hermetic/lock.md). The same assembly adds `config` and `packages` to `csc {}`
and `fsc {}`, next to `project "path"`: a compilation from a project description, with the SDK's
Debug/Release preset and packages restored beforehand by `Described.restore`; see
[csc-syntax.md](csc-syntax.md#from-a-project-description-in-xakehermeticdotnet-project-config-packages)
and [description.md](description.md). Details behind the operations above:
[csc-syntax.md](csc-syntax.md).

`toolset` example, see [samples/toolset.fsx](../samples/toolset.fsx):

```fsharp
"temp/helloworld.exe" ..> csc {
  toolset "4.11.0"
  targetfwk "net-4.6.2"
  src !!"helloworld.cs"
  grefs ["System.dll"]
}
```

### Record syntax: `Csc.compile`

`Csc.compile` takes a `CscSettingsType` (`CscSettings` holds the defaults) and returns the
recipe that compiles; it is what `csc { ... }` itself runs. It replaces the function
`Csc settings` of 3.3, which no longer exists: `do! Csc settings` is now
`do! Csc.compile settings`.

```fsharp
"hw.exe" ..> recipe {
  do! Csc.compile { CscSettings with Src = !! "hw.cs" }
}
```

### Resolving without compiling: `resolve`, `Csc.run`

`csc { ...; resolve }` stops before the compiler and returns the resolved compilation, a
`Csc` record (name, framework, directory, options, defines, sources, hashed dependencies), in a
recipe; record-syntax settings go through `Csc.ofSettings settings`. `Csc.run options c` compiles
such a record and is the only function that starts the compiler:

```fsharp
recipe {
  let! c = csc { src !!"helloworld.cs"; out (File.make "temp/hw.exe"); resolve }
  do! Csc.run RunOptions.Default c
}
```

`resolve` has to come last: an operation after it does not compile. Outside a file rule there is
no target to take the output from, so `out` must be set. `Csc.run` fails the build when a hashed
reference, analyzer or the compiler differs from its recorded SHA-256 (an empty hash is not
checked, and a composed compilation has none).

`RunOptions` (default `RunOptions.Default`):

| Field | Meaning | Default |
|---|---|---|
| `FailOnError` | a compile error fails the build | `true` |
| `CscPath` | compiler executable overriding the one the `Csc` names | `None` |
| `Server` | `Shared of keepAlive: int option` (`/shared`, plus `/keepalive:<n>`) or `InProcess` | `Shared None` (`csc {}` resolves `CSC_SERVER`/`XAKE_CSC_SERVER` itself) |
| `Environment` | environment variables of the compiler process | `[]`; the framework's own on the mono and Framework paths |
| `Throttle` | `(Resource * int) option`: a resource of the script and the units one compile takes; the launch acquires it in place of the `CSC_JOBS` limit, which is then not read | `None` (`CSC_JOBS`) |

`Csc.runOptions settings` builds the options `csc {}` runs with from composed settings: the
settings' `FailOnError`, `CscPath`, `Throttle`, the resolved server and the target framework's
environment.

### Compiler server

Compiles go through the Roslyn compiler server (`VBCSCompiler`) when one sits next to the
compiler, so a build with many `csc` targets does not pay the compiler's startup each time. Turn
it off or tune it in one place for the whole script with the `CSC_SERVER` variable, or per target
with `noserver` / `keepalive`. Precedence, first that is set wins:

1. the target's `noserver` or `keepalive`;
2. the build variable `CSC_SERVER`: `on`, `off`, or a number of keepalive seconds
   (case-insensitive; empty is unset; anything else fails the target);
3. the build variable `XAKE_CSC_SERVER` (`on`/`off`; also `true`/`yes`/`1`, `false`/`no`/`0`;
   anything else fails); the environment variable of that name counts only through the script,
   `var "XAKE_CSC_SERVER" [Env "XAKE_CSC_SERVER"]`;
4. the server, with Roslyn's own keepalive.

The switch is silently skipped (the compile runs in-process) for a compiler that has no
`VBCSCompiler.dll` next to it -- the legacy `csc.exe`, mono's `mcs`, an arbitrary `cscpath` --
for toolchains that need environment variables, and for a compiler under the temp directory.
`CSC_SERVER` is read like `NETFX`, so changing it rebuilds the target. Details:
[csc-server.md](csc-server.md).

### Compiler toolset for the whole script

The script variable `CSC_TOOLSET` is `toolset` for every `csc` target that names none: a
`Microsoft.Net.Compilers.Toolset` version, restored the same way. Precedence: the block's
`toolset`, then `CSC_TOOLSET`, then the SDK's compiler (an empty value counts as unset);
`cscpath` still overrides all three. Setting it project-wide is how a build gets a compiler
that does not depend on what is installed: every compile, and so every lock entry recorded from
it, then names a restorable NuGet compiler with a fixed version instead of whichever SDK the
machine happens to have. Like `CSC_SERVER` it is read as a variable, so changing it rebuilds
the targets that read it.

The SDK compiler is the one from the SDK a `global.json` in (or above) the project root selects,
as `dotnet --version` there reports it; with no `global.json`, the newest SDK installed.

How the compiler and the reference assemblies are located, and how to force a particular
toolchain, is described in [dotnet-build.md](dotnet-build.md).

## fsc

Same shape as `csc`: the operations below, `resolve`, record syntax through `Fsc.compile`.
A `.runtimeconfig.json` declared as a target next to the output is written as for csc
(`["hw.dll"; "hw.runtimeconfig.json"] *..> fsc { src !!"hw.fs" }`).
`targetfwk` is optional, as for csc: with none (and no `NETFX-TARGET`) the target is the SDK's
own .NET framework, and the SDK's `FSharp.Core.dll` is referenced. This needs nothing but the
SDK:

```fsharp
"app.dll" ..> fsc {
  src (fileset { includes "src/*.fs" })
  args ["--utf8output"]
}
```

For netstandard or .NET Framework, name the framework and add framework assemblies by file
name with `grefs`; `FSharp.Core` (and, for .NET Framework, a `netstandard.dll` facade) is
referenced implicitly, so this too needs nothing but the SDK, on any OS:

```fsharp
"app.exe" ..> fsc {
  targetfwk "net-4.6.2"
  src (fileset { includes "src/*.fs" })
  grefs ["System.dll"; "System.Core.dll"]
}
```

| Operation | Value | Meaning |
|---|---|---|
| `targetfwk` | `string` | target framework (`net10.0`, `netstandard2.0`, `net-4.6.2`, ...); default: `NETFX-TARGET`, else the SDK's own .NET framework |
| `src` | `Fileset` | sources, in compile order (a mask: in the fileset's order); a file added under a mask reruns the target |
| `out` | `File` | output (default: the rule's target; the record's `Out` is a `File option`) |
| `target` | `TargetType` | `Library`, `Exe`, ... (default: from the output's extension) |
| `ref` / `refif` / `refs` | `Fileset` | add / add when / set references (`-r:`) |
| `grefs` | `string list` | framework references by file name (`System.dll`, `System.Core.dll`, ...), resolved against the target framework's reference directory and passed as `-r:`; for a .NET target the whole targeting pack is referenced already |
| `resources` / `resourceslist` | `ResourceFileset` | embedded resources; a `.resx` is compiled to `obj/xake/<name>/*.resources` |
| `define` | `string list` | conditional compilation symbols, one `--define:` each |
| `doc` | `File` | xml documentation file (the record's `Doc` is a `File option`) |
| `notailcalls` | -- | `--tailcalls-` |
| `noframework` | -- | kept for compatibility; `--noframework` is always passed now |
| `fscver` | `string` | compiler version, Windows registry provider only (also `FSCVER`) |
| `toolset` | `string` | the compiler from a package instead of the SDK: `<version>` of `Xake.FSharp.Compiler`, or `<id>/<version>` (also `FSC_TOOLSET`); see below |
| `platform` | `TargetPlatform` | recorded, not passed to fsc (it never was) |
| `args` | `string list` | extra arguments, appended last |
| `nofailonerror` | -- | a compile error does not fail the build |
| `throttle` | `Resource * int` | launch the compiler under this resource of the script, that many units per compile, in place of the `FSC_JOBS` limit |
| `project` | `string` | compile what a project description (`xake.project.json`) describes; see [description.md](description.md) |
| `resolve` | -- | return the resolved `Fsc` instead of compiling; must be the last operation |

The arguments are always fsc's `--name:value` form (`-r:` for references), on every OS. The
task passes `--noframework` and the framework's reference assemblies as ordinary `-r:`
references: for .NET (`net10.0`, the default, or any `netN.0` the SDK knows) every assembly
of the targeting pack -- installed with the SDK, else restored from NuGet as for `csc` -- plus
`--targetprofile:netcore`, for netstandard `netstandard.dll` plus
`--targetprofile:netstandard`, for .NET Framework `mscorlib.dll` and a `netstandard.dll` facade.
Unless a `ref` already names an `FSharp.Core.dll`, one is referenced: for netstandard and .NET
Framework the `FSharp.Core` NuGet package at `DotNetFwk.fsharpCoreVersion` (8.0.100, what Xake
itself pins) or the script variable `FSHARP_CORE_VERSION`, its `lib/netstandard2.0` build
(`lib/netstandard2.1` for netstandard2.1), restored into the package cache on first use; for a
.NET target the same package's `lib/netstandard2.1` build when `FSHARP_CORE_VERSION` is set or a
`toolset` names the compiler, else the SDK's (next to `fsc.dll`, the version the compiler ships
with; `HERMETIC=on` requires the variable or `toolset`, since the SDK's file cannot be restored).
Never the toolset package's own `FSharp.Core.dll`: fsc copies the referenced one next to the
output, and the package's is ReadyToRun for linux-x64. The package build
references `netstandard 2.0.0.0`, so a .NET Framework target also gets a type-forwarding
`netstandard.dll`: the reference assemblies' own `Facades/netstandard.dll` from 4.7.1 on, below
that the one in the `Microsoft.NET.Build.Extensions` 2.2.101 package
(`msbuildExtensions/Microsoft/Microsoft.NET.Build.Extensions/net461/lib/netstandard.dll`,
byte-identical to the SDK's `Microsoft/Microsoft.NET.Build.Extensions/net461/lib/netstandard.dll`),
restored like the others (unless a `ref` names a `netstandard.dll`). `NETStandard.Library`'s `netstandard.dll` is not used there: it
defines the types rather than forwarding them, and fsc then fails on clashes with `mscorlib`.
Every implicit reference is recorded in the resolved `Fsc` like any other. `csc` gets none of
this: it needs no FSharp.Core, and C# compiles for .NET Framework without the facade.

fsc copies the referenced `FSharp.Core.dll` next to the output (`args ["--nocopyfsharpcore"]`
turns that off). It does not copy the facade, and neither does Xake: an fsc-built exe for
.NET Framework below 4.7.2 needs a runtime `netstandard.dll` next to it (from 4.7.2 the
runtime has one; msbuild copies the SDK's facades into such an output, Xake does not).
fsc creates the directory of `--out` and the task that of `doc`.

`define` takes one symbol per switch: unlike `csc`, `fsc` reads `--define:A;B` as a single
symbol named `A;B`, so the task emits a separate `--define:` for each.

The compiler is the SDK's `<sdk>/FSharp/fsc.dll` (the SDK a `global.json` in or above the project
root selects), started as `dotnet fsc.dll`, unless `toolset` (else the script variable
`FSC_TOOLSET`) names a compiler package: then it is that package's `tools/fsharp/fsc.dll`, restored
into the build's package folder when missing, and its lock entry carries the file's hash like any
package file. A compiler package is the `FSharp/` folder of an official .NET SDK, unchanged, under
`tools/fsharp/` (`Xake.FSharp.Compiler`, made and published by `OlegZee/xake-fsharp-compiler-pack`;
the versions there are: https://www.nuget.org/packages/Xake.FSharp.Compiler;
`<id>/<version>` names another package of that shape). Its version is the SDK version, and a
fourth part is a revision that only fixes the packaging -- `tools/fsharp/` is the same in every
revision of a version:

| `toolset` | the compiler package |
|---|---|
| `"10.0.403"` | the newest revision: the highest of `10.0.403`, `10.0.403.1`, ... that NuGet finds (`DotNetFwk.restoreLatestRevision`, a restore of the floating `10.0.403.*`; with `NUGET_FETCH=off`, the highest already in the package folder) |
| `"10.0.403.1"`, `"10.0.403.0"` | exactly that one (`.0` is the first publication, `10.0.403`; `.1` exists only once a repackaging is published) |
| `"11.0.100-preview.3.25201.16"` | exactly that one (a prerelease never floats) |

A lock records the revision it resolved, so a replay never floats; `update-locks` (any re-recording)
resolves a bare version again and moves to a newer revision, which changes the lock's path but
not the compiler. A lock's package graph lists the compiler package (with its nupkg sha512)
only when the project also references it, for example
`<PackageReference Include="Xake.FSharp.Compiler" Version="10.0.403" PrivateAssets="all" />`;
the graph then keeps that version until `LOCK_REFRESH=Xake.FSharp.Compiler`, so refresh it together
with `toolset`. Otherwise the replay restores it by id and version and checks `fsc.dll` against the lock's hash,
not the nupkg (as for the csc toolset and reference packs). `toolset` replaces the compiler
only: references and environment variables still come from the target framework.

fsc runs on the .NET runtime of its SDK's major.minor, whatever SDK the build itself uses. The lowest
patch is in the package's `tools/fsharp/fsc.runtimeconfig.json`: 10.0.403 needs the .NET runtime
10.0.14 or a later 10.0 patch.

A published compiler package holds the SDK's linux-x64 files in `tools/fsharp/`, which are
ReadyToRun images for linux-x64. The runtime of macOS or Linux arm64 refuses to load them
(`BadImageFormatException`, fsc exits with 134) unless ReadyToRun is off for the process; the IL
then runs through the JIT, with the same output, the start is slower. Windows refuses another
platform's images even with ReadyToRun off, so the package also carries the win-x64 and
win-arm64 SDKs' compilers in `tools/fsharp-win-x64/` and `tools/fsharp-win-arm64/`, listed with
their files' sha256 in the package's `provenance.json` (`variants`). A lock always names the main
compiler, `tools/fsharp/fsc.dll`, with its hash, so locks stay the same on every OS. On a
platform that has its own folder (`tools/fsharp-<rid>/`), the runner still checks the main
`fsc.dll` against the lock, then checks every file of that folder against `provenance.json`
(the same files, each with its sha256; a mismatch fails naming the file) and runs that
`fsc.dll` instead (traced: `running tools/fsharp-win-x64/fsc.dll (this platform's variant of
<package>)`). That check is weaker than a hash in the lock: `provenance.json` and the variant's
files could be replaced together; it is the level of the package's other files today, which
only the nupkg's sha512 covers, at fetch time. For the compiler that runs, the runner reads its PE header and, for a
ReadyToRun image of another platform than the machine's, starts it with `DOTNET_ReadyToRun=0`
(traced: `fsc.dll is ReadyToRun for linux-x64; running it with DOTNET_ReadyToRun=0 on
osx-arm64`); an explicit `DOTNET_ReadyToRun` in the environment is left alone. MSBuild users of
the package's `build/` targets on such a platform set `DOTNET_ReadyToRun=0` themselves: the F#
targets pass no environment to the `Fsc` task. There is no
`fscpath`, and `fscver`/`FSCVER` only matter to the Windows registry provider (an installed
full-framework `fsc.exe`, untested).

### Record syntax: `Fsc.compile`

`Fsc.compile` takes an `FscSettingsType` (`FscSettings` holds the defaults) and returns the recipe
that compiles; it is what `fsc { ... }` runs. It replaces the function `Fsc settings` of 3.4:
`do! Fsc settings` is now `do! Fsc.compile settings`.

```fsharp
"hw.dll" ..> recipe {
  do! Fsc.compile { FscSettings with Src = !! "hw.fs" }
}
```

### Resolving without compiling: `resolve`

`fsc { ...; resolve }` (or `Fsc.ofSettings settings`) stops before the compiler and returns the
resolved compilation, an `Fsc` record with the same fields as `Csc` (name, framework, directory,
options, defines, sources, generated files, resx pairs, dependencies with the compiler and the
references; `Analyzers` is always empty). `Options` is in fsc's own spelling with the markers
`@Sources`, `@References`, `@Defines`; `FscArgs` parses and formats fsc command lines the way
`CscArgs` does csc's. `Fsc` has the labels of `Csc`, so constructing one by hand takes qualified
labels (`{ Fsc.Name = ...; ... }`), and `Fsc.ofArgs` builds one from a command line.

`Fsc.run options f` compiles such a record through the same runner as `Csc.run`: generated
files written back, output directories created (`--doc:` included), resx compiled, every input
`needFiles`d, and the SHA-256 of every hashed reference and of `fsc.dll` verified before the
compiler starts (`Fsc.rehash` records them; an empty hash is not checked). The arguments go
into a response file.

```fsharp
recipe {
  let! f = fsc { src !!"hw.fs"; out (File.make "out/hw.dll"); resolve }
  do! Fsc.run FscRunOptions.Default f
}
```

`FscRunOptions` (default `FscRunOptions.Default`; `Fsc.runOptions settings` builds them from
composed settings):

| Field | Meaning | Default |
|---|---|---|
| `FailOnError` | a compile error fails the build | `true` |
| `FscPath` | compiler executable overriding the one the `Fsc` names, run directly | `None` |
| `Environment` | environment variables of the compiler process | `[]`; the framework's own on the mono and registry paths |
| `Throttle` | a resource of the script and the units one compile takes, in place of the `FSC_JOBS` limit | `None` (`FSC_JOBS`) |

There is no compiler server for fsc. Like `FscRunOptions`' labels, which overlap `RunOptions`',
construct it with qualified labels or from `FscRunOptions.Default with ...`.

### Compiling what a project file describes

A script that wants exactly what `dotnet build` would compile for an existing `.fsproj` does not
re-describe it as `fsc {}` settings: `Project.import` in the `Xake.Hermetic.Dotnet` assembly asks msbuild
for the compiler's own command line (a design-time build) and records it in a lock, and
`Lock.compile` replays it through `Fsc.run`. See [hermetic/lock.md](hermetic/lock.md).
`fsc { project "path"; config "Release"; packages p }` builds from a project description
([csc-syntax.md](csc-syntax.md#from-a-project-description-in-xakehermeticdotnet-project-config-packages)).

## satellite

A satellite assembly (`<out>/<culture>/<Asm>.resources.dll`) for a built main assembly, the
template, without a project or a lock (4.3.0). The rule's target is the output and its folder the
culture:

```fsharp
open Xake.Typed
type SatelliteG = { cfg: string; fwk: string; name: string; culture: string; asm: string }
let Satellite = Target<SatelliteG> "out/(cfg:*)/(fwk:*)/(name:*)/(culture:*)/(asm:*).resources.dll"

Satellite.Rule (fun m ->
    satellite {
        template $"out/{m.cfg}/{m.fwk}/{m.name}/{m.name}.dll"   // version, attributes, public key, framework
        keyfile "key.snk"                                       // or publicsign / delaysign; none for an unsigned template
        resources (resourceset { prefix "Lib"; basedir $"translations/{m.culture}"; includes "**/*.resx" })
        attribute "AssemblyCopyright" "(c) 2026 Example"        // optional: replaces the read one
    })
```

The compile is the one of SDK 10's `CoreGenerateSatelliteAssemblies`, the same core as the
hermetic `Locks.satellite` ([hermetic/lock.md](hermetic/lock.md#satellite-assemblies)):

- **the template** is `need`ed (a dll the script downloads and places is fine, it need not be
  built here). From its metadata, the same on every OS: the version, the attributes (Company,
  Description, FileVersion, Product when stated; Copyright and Title, else `" "`;
  InformationalVersion, else the version; one stated as `""` left out), the public key, the target
  framework and the neutral resources' names; and whether it was optimized, so a Debug assembly gets a Debug
  satellite (`/optimize-`);
- **the references**: `mscorlib`, `netstandard` and `System.Runtime` of the template's framework,
  found as `csc { }` finds a framework (`targetfwk` given and different from the template's fails);
- **the resources**: resource sets (`resourceset`), read with `getFiles`, so an added translation
  rebuilds. A file is named as the set names it, the target's culture put in and the file's own
  culture suffix taken out (`Strings.resx` and `Strings.ja.resx` in `ja/` ->
  `Lib.Strings.ja.resources`; `Logo.png` -> `Lib.Logo.png`); a `.resx` or `.restext` is compiled,
  any other file embedded as is. A file of another culture, a manifest name twice, or no file at
  all fails;
- **the checks**: the culture as .NET spells it (`zh-CN`); the satellite's public key token equal to
  the template's (signed template without `keyfile` fails, and so does a key file of another key);
  each `X.<culture>.resources` with its `X.resources` in the template, else a warning, or a failure
  with `neutralcheck NeutralCheck.Fail`.

| operation | meaning |
|---|---|
| `template path` | the main assembly (required) |
| `resources set` | a `resourceset`; accumulates |
| `keyfile path`, `publicsign`, `delaysign` | the key switches, as the main compile's |
| `attribute name value` | an assembly attribute replacing (or adding to) the read one: `"AssemblyFileVersion"`, `"AssemblyCopyright"`, ... |
| `neutralcheck NeutralCheck.Fail` | a resource without its neutral one fails (default `Warn`) |
| `targetfwk fwk` | checked against the template's |
| `args [...]` | more switches of those the SDK passes on from the main compile (`/pathmap:...`, `/features:...`); any other is left out with a warning |
| `failonerror false` | as `csc`'s |

Which satellites to build -- the cultures, the folders -- is the script's: it `need`s the targets.

## msbuild

```fsharp
"build" => msbuild {
  buildfile "MySolution.sln"
  target "Rebuild"
  prop ("Configuration", "Release")
  maxcpu 0            // one process per processor
  verbosity Minimal
}
```

`target`/`prop` accumulate; `targets`/`props` set the whole list at once.

## resourceset and resgen

`resourceset` describes a set of embedded resources and their naming:

```fsharp
let strings = resourceset {
  prefix "Sample.Application"
  dynamic true        // derive the rest of the name from the file location
  files (fileset { includes "**/*.resx" })
}

"app.dll" ..> csc { src !!"src/*.cs"; resources strings }
```

`resgen` compiles resx files to standalone `.resources` on any host, `dotnet fsi` included:

```fsharp
"resources" => resgen { resources strings; targetdir "out" }
```

## Script variables

The variable model itself (the `XAKE__` environment source, errors, migration from 3.15) is in
Xake's [variables.md](https://github.com/OlegZee/Xake/blob/dev/docs/variables.md); this section
lists the variables the .NET tasks read.

| Variable | Effect |
|----------|--------|
| `NETFX` | Framework whose tools are used, overriding the target framework |
| `NETFX-TARGET` | Default `targetfwk` for all compiler tasks; unset, they target the SDK's own .NET framework |
| `FSCVER` | F# compiler version `fsc` asks for (Windows registry provider only) |
| `CSC_SERVER` | `csc` compiler server: `on`, `off` or keepalive seconds; overridden by a target's `noserver`/`keepalive`, overrides `XAKE_CSC_SERVER` |
| `XAKE_CSC_SERVER` | `csc` compiler server when `CSC_SERVER` is unset: `on` or `off` (default `on`) |
| `CSC_JOBS` / `FSC_JOBS` | At most this many `csc` / `fsc` processes at once (`0` or unset: unlimited); not a dependency, changing it rebuilds nothing; a target's `throttle` takes its place (see [csc-server.md](csc-server.md#limiting-concurrent-compiles-csc_jobs-fsc_jobs)) |
| `CSC_TOOLSET` | `csc` compiler package version (`Microsoft.Net.Compilers.Toolset`) for targets with no `toolset`; empty or unset means the SDK's compiler |
| `FSC_TOOLSET` | `fsc` compiler package for targets with no `toolset`: a version of `Xake.FSharp.Compiler`, or `<id>/<version>`; empty or unset means the SDK's compiler (see [fsc](#fsc)) |
| `NUGET_PACKAGES` | The build's package folder, relative to the project root or absolute; default `.packages`; the environment variable of the same name is not read (see below) |
| `NUGET_FETCH` | `off` turns off every download into the package folder (a missing package fails the build); default `on`; any other value than on/off fails |
| `NETCORE_REF_VERSION` | Pins of the `Microsoft.NETCore.App.Ref` targeting pack, one per major.minor (`6.0.36;7.0.20`); a pinned `netN.0` target always compiles against the NuGet package at that version, never an installed pack (see [csc](#csc)) |
| `NETFX_REFERENCE_ASSEMBLIES_VERSION` | Version of the `Microsoft.NETFramework.ReferenceAssemblies.*` packages .NET Framework targets compile against (default 1.0.3) |
| `NETSTANDARD_LIBRARY_VERSION` / `NETSTANDARD_LIBRARY_REF_VERSION` | Versions of the `NETStandard.Library` (netstandard2.0, default 2.0.3) and `NETStandard.Library.Ref` (netstandard2.1, default 2.1.0) reference packages |
| `FSHARP_CORE_VERSION` | `FSharp.Core` package version `fsc` references by default (8.0.100); for a `netN.0` target only when set or with a toolset, else the SDK's own |
| `HERMETIC` | `on`: every composed `csc`/`fsc` compilation must name only paths under the project root and the build's package folder (`NUGET_PACKAGES`); fsc's compiler comes from a package (`FSC_TOOLSET`) or from an SDK `global.json` pins exactly (`rollForward: disable`). Missing configuration fails at resolve time naming the variable that fixes it. `on`/`off` (also `true`/`yes`/`1`, `false`/`no`/`0`), default `off`; see [dotnet-build.md](dotnet-build.md#hermetic-mode) |

```bash
dotnet fsi build.fsx -- -- build -d NETFX-TARGET:net-4.6.2
dotnet fsi build.fsx -- -- build -d CSC_SERVER:off
```

Names such as `net-4.6.2`, `sdk-net462` and `mono-4.5` select both the framework and, through
the prefix, the provider that supplies the tools. See
[dotnet-build.md](dotnet-build.md#how-to-switch).

### Where packages go

Xake restores a few NuGet packages itself: the `toolset` compilers (`toolset`, `CSC_TOOLSET`,
`FSC_TOOLSET`),
the reference packs (`NETStandard.Library` for netstandard2.0,
`Microsoft.NETFramework.ReferenceAssemblies.*` for .NET Framework) and `fsc`'s default
`FSharp.Core`. They go to, and are read from, one package folder:

1. the build variable `NUGET_PACKAGES` -- `var "NUGET_PACKAGES" ".nuget/packages"` in
   `xakeScript`, or `-d NUGET_PACKAGES:.nuget/packages` on the command line (`-d` wins over
   `var`); a relative path is under the project root. Every compile reads it, so changing it
   rebuilds them;
2. else `.packages` under the project root.

The child `dotnet restore` gets the folder as its environment variable `NUGET_PACKAGES`, so NuGet
puts the packages there. The environment variable is not read by Xake itself (4.0); to take it,
`var "NUGET_PACKAGES" [Env "NUGET_PACKAGES"]`.

`csc { ...; lock "app.json" }` and `fsc { lock }` (`Xake.Hermetic.Dotnet` assembly) use the same folder
and write it in the lock as `$(NuGetPackageRoot)`; there is no per-target folder.
`DotNetFwk.locateFramework` and
`locateFrameworkIn`, which run without a build, have no build variables and use the
machine's cache, `~/.nuget/packages`.

Turning fetching off: `-d NUGET_FETCH:off` (or `var "NUGET_FETCH" "off"`) makes Xake download
nothing, for CI with a warm cache; a package missing from the folder then fails the build before
the compiler runs, naming the package and version and saying fetching is off. `nofetch` after
`lock` is the same for one locked target.

The packages an F# script itself references with `#r "nuget: ..."` are restored by `dotnet
fsi` before the script, and so before Xake, runs: the build variable cannot reach them. Set the
environment variable `NUGET_PACKAGES` for those.

The variables Xake.Dotnet reads are also exported as a schema a script MAY import, to list them
in `--help` and the banner and to feed them from the environment by copy-and-update (an option,
not needed for the defaults):

```fsharp
xakeScript {
    varschema { DotNetVars.Default with NUGET_PACKAGES = Var.string(envVar = "NUGET_PACKAGES") |> withDefault ".packages" }   // + env NUGET_PACKAGES (without envVar: XAKE__NUGET_PACKAGES)
}
```

`DotNetVars.Default` has `NUGET_PACKAGES`, `NUGET_FETCH`, `HERMETIC`, `CSC_SERVER`,
`XAKE_CSC_SERVER`, `CSC_JOBS`, `FSC_JOBS`: string fields named by the variable, `-d` only, with the
library's defaults. The library reads them with `Var.read<'t> "NAME"`, which trusts whatever
declaration the script gave the name and checks only its type.
