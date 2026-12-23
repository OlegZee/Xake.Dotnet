# Session: release-5.1.0

**Released: 5.1.0 (2026-12-23).** Nothing is open.

Branch `feature/release-5.1.0` from `dev` at `a61c8f5`. Goal: release `Xake.Dotnet` 5.1.0, whose one
feature is `docs/features/fsc-toolset/`.

- A test on the published `Xake.FSharp.Compiler` 10.0.403 runs in every CI job; the new job
  `windows-arm64` runs it with the variant tests on Windows arm64. Windows must run its own
  `tools/fsharp-<rid>/`: the part that had only unit tests before.
- `build.fsc.fsx` bootstraps on `Xake.Dotnet 5.0.0`. `#r` lines in the docs name 5.1.0.

## Next step

None.
