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
   `build/<id>.targets` setting `DotnetFscCompilerPath` for MSBuild users. Packer and release
   workflow: https://github.com/OlegZee/xake-fsharp-compiler-pack.
2. Here: `fsc { toolset "<version>" }` / `FSC_TOOLSET`, as for csc. The compiler is the package's
   `tools/fsharp/fsc.dll`, restored by `DotNetFwk.restorePackage`; the lock records it under
   `$(NuGetPackageRoot)` with its hash, the replay's restore step brings it back (already in
   `Lock.ensureCompilerAvailable` and `Restore`, written for the csc toolset). With a toolset, the
   .NET default `FSharp.Core` is the `FSharp.Core` package. A compiler that is ReadyToRun for
   another platform runs with `DOTNET_ReadyToRun=0` (decision B, below).

## Decisions (owner, 2026-12-14..20)

- Package `Xake.FSharp.Compiler`; packer repository `OlegZee/xake-fsharp-compiler-pack`; a
  package is published by a GitHub release whose tag is its version (a prerelease builds and
  attaches, the release publishes); packages cut from the linux-x64, win-x64 and win-arm64
  archives; PowerShell pinned.
- Revisions: a fourth version part fixes the packaging only (same `tools/fsharp/`). `toolset
  "10.0.405"` takes the newest revision, `"10.0.405.1"` / `"10.0.405.0"` exactly that one.

- Compiler as a NuGet package, not the SDK archive per build (the package carries the compiler
  only, it is fetched once into the package folder; the SDK is needed at most at import).
- Only F#: C# uses the official `Microsoft.Net.Compilers.Toolset`.
- The packer is PowerShell (`pack.ps1`), not Python.
- **B (2026-12-20)**: packages stay one platform's SDK files byte for byte; Xake runs a compiler
  that is ReadyToRun for another platform with `DOTNET_ReadyToRun=0`. Rejected: IL-only builds
  from Microsoft's `Microsoft.FSharp.Compiler` package on the dotnet-tools feed (`fsc.dll`,
  `fsi.dll` match the SDK's MVIDs, `FSharp.Compiler.Service.dll` and `FSharp.Core.dll` do not:
  not the SDK's compiler byte for byte), and one package per platform (lock paths would differ by
  OS).
- **win-x64 as the source (2026-12-20; replaced on 2026-12-23, below)**: linux-x64 images do not load on Windows even with
  `DOTNET_ReadyToRun=0` (its loader checks the machine type); win-x64 images run natively on
  win-x64 and load on Linux and macOS with it. The CI smoke: 10.0.403 cut from win-x64 gave the
  same `smoke.dll` (`0237f1aa…`) on win-x64, linux-x64, linux-arm64 and osx-arm64, and so did the
  linux-x64 cut on osx-arm64.
- **Two targets (2026-12-21)**: Windows on arm64 cannot load the x64 images (an arm64 process),
  and x64 emulation was rejected; packages also carry the win-arm64 SDK's compiler in
  `tools/fsharp-win-arm64/`. The lock keeps naming `tools/fsharp/fsc.dll` with its hash (the
  same lock on every OS); on win-arm64 the runner checks the variant's files against the
  package's `provenance.json` and runs it. That check is weaker than a hash in the lock
  (`provenance.json` and the variant could be replaced together), the same level as the
  package's other files today. CI smoke of the pack repository: the same output on win-x64,
  win-arm64 (the variant), linux-x64, linux-arm64 and osx-arm64.
- **Three cuts (2026-12-23)**: `tools/fsharp/` is linux-x64's, Windows runs
  `tools/fsharp-win-x64/` or `tools/fsharp-win-arm64/`. The win-x64 images do not load on Apple
  Silicon with macOS 27: 10 of the 19 assemblies fail ("The data is invalid", 0x8007000D),
  exactly those whose `.data` section is off a 16 KB boundary (Windows sections are aligned to
  4 KB, the memory pages are 16 KB), and fsc exits with 1 and no message. The same bytes passed
  on the `macos-15` runner. The linux-x64 images all load on that Mac. On Windows x64 the
  compiler that runs is now checked against `provenance.json`, not the lock (as on win-arm64).

## Facts found

- The SDK's `fsc.dll`, `FSharp.Compiler.Service.dll`, `FSharp.Core.dll` are ReadyToRun images for
  one OS/arch (machine `0xEC20` osx-arm64 on this Mac, `0xFD1D` linux-x64 in the CI-built
  package) with their IL kept. ReadyToRun does not change the output: the self-build with
  `DOTNET_ReadyToRun=0` gave byte-identical dlls (10-11 s instead of 7-8 s, osx-arm64 package on
  osx-arm64).
- An earlier note here said a package cut from one platform runs on the others through the JIT.
  That was never tested across platforms, and it is wrong: the CI-built linux-x64 10.0.403 package
  fails on osx-arm64 with `BadImageFormatException` (fsc exit 134), and runs with
  `DOTNET_ReadyToRun=0` (2026-12-20). With the runner's switch the self-build passes `clean build
  check` on macOS with that package. Packages cut per machine from installed SDKs would still
  differ by platform; the published ones all come from the same three official archives.
- The runtime is not pinned: `fsc.runtimeconfig.json` asks for Microsoft.NETCore.App 10.0.15 with
  the default roll-forward (latest patch). Between two trial runs this machine moved from 10.0.15
  to 10.0.16; the self-build's dlls stayed byte-identical. fsc is always given `--noframework` and
  explicit references here, so the runtime it runs on is not a reference source.

## Open (owner)

- `Xake.FSharp.Compiler` 10.0.403 is on nuget.org (2026-12-23); the self-build and its replay from
  the lock pass with it from there on macOS 27. Other SDK versions are published as needed.
- A lock made with `FSC_TOOLSET` alone does not list the compiler package in its package graph
  (no nupkg sha512): checked on the self-build (2026-12-20); the replay restores it by id and
  version and checks `fsc.dll`. A private `PackageReference` to the package adds it to the graph.
- The lock hashes only `tools/fsharp/fsc.dll`; the package's other files (`FSharp.Compiler.Service.dll`,
  `FSharp.Core.dll`, ...) are checked through the nupkg's sha512 when it is fetched, not when the
  package folder already has them (the same as for the csc toolset).

- Whether the lock should record the runtime fsc ran on (`dotnet exec --fx-version` would make it
  exact, at the cost of failing where that patch is not installed).
