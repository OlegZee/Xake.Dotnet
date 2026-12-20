# Session: fsc-toolset

Branch `feature/fsc-toolset` from `dev` at `41fa6e8`, in the worktree `../Xake.Dotnet-fsc-toolset`
(the main checkout stays on `dev`). Goal and decisions: `brief.md`.

## State at 2026-12-20

Committed on `feature/fsc-toolset`, PR to `dev` opened. The packer and its release workflow are
https://github.com/OlegZee/xake-fsharp-compiler-pack; the local trial (a clone of this repository
building itself on a package) is outside the repository, in `../fsharp-compiler-pack`.
The packer is `pack.ps1` (PowerShell): its package entries are byte-identical to the earlier
Python packer's; run on PowerShell 7.7.1 (Homebrew, .NET 11) and 7.6.11 (dotnet tool, .NET 10;
the 7.7.1 dotnet tool crashes on macOS). The deflate bytes differ between those .NET versions.

- `Fsc.fs` +60: `toolset` / `FSC_TOOLSET` resolved before the FSharp.Core default; the compiler
  path order is toolset, then the SDK's `fsc.dll`, then the other providers.
- Tests: the package is made by copying the SDK's `FSharp/` folder into the test's package folder
  as `Test.FSharp.Compiler/1.0.0-test` (no network).
- `dotnet fsi build.fsx -- -- build test pack`: all green, 546 tests in 8 slices.

- Revisions (2026-12-20): a bare `10.0.405` floats to the newest revision through a NuGet
  restore of `10.0.405.*` (`DotNetFwk.restoreLatestRevision`), `10.0.405.N` / `.0` are exact.
  Checked by a real restore: `10.0.405.*` picks `10.0.405.1` and not `10.0.406`, and `10.0.405`
  when no revision exists.
- A lock made with `FSC_TOOLSET` alone has no compiler package in its graph (no nupkg sha512);
  the replay still restores it from an empty folder and checks `fsc.dll` (checked on a copy of
  the self-build).

- Decision B (2026-12-20): the CI-built linux-x64 package failed on osx-arm64
  (`BadImageFormatException`, exit 134). `CompilerRunner.ReadyToRun` reads the compiler's PE
  header and starts a ReadyToRun image of another platform with `DOTNET_ReadyToRun=0` (an
  explicit setting is kept). The trial self-build on macOS with the linux-x64 10.0.403 package:
  `import update-locks clean build check` exit 0, traced `fsc.dll is ReadyToRun for linux-x64;
  running it with DOTNET_ReadyToRun=0 on osx-arm64`. No repository test with a foreign package
  (no offline fixture): the decode is unit-tested on machine values.
- With a toolset the .NET default FSharp.Core is the FSharp.Core package, no longer the compiler
  package's (a ReadyToRun copy fsc would put into the output).

## Next step

CI on the PR, then the owner's review and the open questions in `brief.md`.
