# Brief: the F# compiler from a package (`fsc { toolset }`, `FSC_TOOLSET`)

## Problem

A lock names fsc as `$(DotnetRoot)/sdk/<v>/FSharp/fsc.dll`: it builds only where that exact SDK
is installed (the committed self-build locks name 10.0.403; a machine with 10.0.404 fails at once:
"the lock names the compiler of SDK 10.0.403 ..., which is not installed"). C# has the way out,
`csc { toolset }` with `Microsoft.Net.Compilers.Toolset`; F# had none, because Microsoft
publishes no current F# compiler package (`Microsoft.FSharp.Compiler` and
`FSharp.Compiler.Tools` stopped in 2019).

## Solution

1. A compiler package, made outside this repository: the `FSharp/` folder of an official SDK,
   byte for byte, under `tools/fsharp/` (no `lib/`; `library-packs/` left out), version = SDK
   version, `provenance.json` with every file's sha256 and the source archive, and
   `build/<id>.targets` setting `DotnetFscCompilerPath` for MSBuild users. Draft packer and trial:
   `fsharp-compiler-pack` (a sibling folder, its own repository to be).
2. Here: `fsc { toolset "<version>" }` / `FSC_TOOLSET`, as for csc. The compiler is the package's
   `tools/fsharp/fsc.dll`, restored by `DotNetFwk.restorePackage`; the lock records it under
   `$(NuGetPackageRoot)` with its hash, the replay's restore step brings it back (already in
   `Lock.ensureCompilerAvailable` and `Restore`, written for the csc toolset). With a toolset, the
   .NET default `FSharp.Core` is the package's, next to its `fsc.dll`.

## Decisions (owner, 2026-12-14..20)

- Package `Xake.FSharp.Compiler`; packer repository `OlegZee/xake-fsharp-compiler-pack`; a
  package is published by a GitHub release whose tag is its version (a prerelease builds and
  attaches, the release publishes); packages cut from the linux-x64 archive; PowerShell pinned.
- Revisions: a fourth version part fixes the packaging only (same `tools/fsharp/`). `toolset
  "10.0.405"` takes the newest revision, `"10.0.405.1"` / `"10.0.405.0"` exactly that one.

- Compiler as a NuGet package, not the SDK archive per build (the package carries the compiler
  only, it is fetched once into the package folder; the SDK is needed at most at import).
- Only F#: C# uses the official `Microsoft.Net.Compilers.Toolset`.
- The packer is PowerShell (`pack.ps1`), not Python.

## Facts found

- The SDK's `fsc.dll`, `FSharp.Compiler.Service.dll`, `FSharp.Core.dll` are ReadyToRun images for
  one OS/arch (machine `0xEC20`, osx-arm64, on this Mac) with their IL kept. A package cut from one
  platform's SDK runs on the others through the JIT, with the same output: the trial's self-build
  with `DOTNET_ReadyToRun=0` took 10-11 s instead of 7-8 s and gave byte-identical dlls. So one
  package per version, cut from one canonical platform's archive, gives one hash on every OS (the
  locks stay equal across OSes); packages cut per machine from installed SDKs would not.
- The runtime is not pinned: `fsc.runtimeconfig.json` asks for Microsoft.NETCore.App 10.0.15 with
  the default roll-forward (latest patch). Between two trial runs this machine moved from 10.0.15
  to 10.0.16; the self-build's dlls stayed byte-identical. fsc is always given `--noframework` and
  explicit references here, so the runtime it runs on is not a reference source.

## Open (owner)

- No compiler package is published yet; until one is, `toolset`/`FSC_TOOLSET` needs a local feed.
- A lock made with `FSC_TOOLSET` alone does not list the compiler package in its package graph
  (no nupkg sha512): checked on the self-build (2026-12-20); the replay restores it by id and
  version and checks `fsc.dll`. A private `PackageReference` to the package adds it to the graph.
- The lock hashes only `tools/fsharp/fsc.dll`; the package's other files (`FSharp.Compiler.Service.dll`,
  `FSharp.Core.dll`, ...) are checked through the nupkg's sha512 when it is fetched, not when the
  package folder already has them (the same as for the csc toolset).

- Whether the lock should record the runtime fsc ran on (`dotnet exec --fx-version` would make it
  exact, at the cost of failing where that patch is not installed).
