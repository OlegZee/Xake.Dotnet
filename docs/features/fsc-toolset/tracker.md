# Tracker: fsc-toolset

One line per item. Status as of 2026-12-20.

## Done

- [x] Packer in PowerShell (`pack.ps1`): entries byte-identical to the Python packer's

- [x] Trial outside the repository: packer, packages for SDK 8.0.428 / 10.0.404 / 11.0.101, the self-build on the package (clean, reproducible, tamper-detected)
- [x] `Fsc.fs`: `Toolset` field, `parseToolset`, `restoreToolsetCompiler`, `FSC_TOOLSET`
- [x] `Dotnet.fsc.fs`: `toolset` operation
- [x] `HermeticMode.fs`: message 6 names `FSC_TOOLSET`
- [x] Tests: `FscToolsetTests.fs` (6), `RecordShapeTests.fs`, `HermeticModeTests.fs` message 6
- [x] Docs: `tasks.md`, `dotnet-build.md`, `hermetic/hermetic-mode.md`, `hermetic/lock.md`, release notes "Unreleased"

## Open

- [x] `dotnet fsi build.fsx -- -- build test pack`: all green (546 tests in 8 slices)
- [ ] Owner: the open question of `brief.md` (runtime pin)
- [x] Commit, push, PR to `dev`
- [x] Revisions: `parseToolset` floats a bare version, `DotNetFwk.restoreLatestRevision` (NuGet floating restore; fetch off: newest present), `normalizeVersion`; tests (feed with two revisions)
- [x] B: `CompilerRunner.ReadyToRun` (foreign ReadyToRun compiler -> `DOTNET_ReadyToRun=0`), unit tests; trial on macOS with the CI-built linux-x64 package passes
- [x] Toolset: .NET default FSharp.Core from the FSharp.Core package
- [x] Docs: wrong cross-platform JIT claim corrected (`brief.md`, `lock.md`), `tasks.md`, release notes
- [x] Two targets: `CompilerRunner.Variant` runs `tools/fsharp-<rid>/fsc.dll` (win-arm64) after checking it against `provenance.json`; the lock keeps `tools/fsharp/fsc.dll`; unit tests (choice, verification: changed, extra, missing, unlisted)
- [x] Three cuts (linux-x64 main, win-x64 and win-arm64 variants): docs only, `CompilerRunner.Variant` takes any `tools/fsharp-<rid>/`
- [x] `Xake.FSharp.Compiler` 10.0.403 published on nuget.org; the self-build and the lock's replay pass with it (macOS 27)
- [x] PR #26 squash-merged into `dev`

## Later

- Run the Windows variant selection through Xake on a real Windows machine (x64, arm64): unit tests only so far.
- Release of Xake.Dotnet with this feature (the "Unreleased" notes).
- The fsc self-build (`build.fsc.fsx`) on `FSC_TOOLSET` once an Xake.Dotnet with it is published
  (its locks then stop naming SDK 10.0.403).
- `Project.import` already records a package compiler when a project sets `DotnetFscCompilerPath`
  from the package's `build/` targets; not covered by a test here.
